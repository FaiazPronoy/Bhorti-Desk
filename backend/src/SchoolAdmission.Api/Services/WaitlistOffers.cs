using System.Data;
using Dapper;
using SchoolAdmission.Api.Configuration;
using SchoolAdmission.Api.Domain;

namespace SchoolAdmission.Api.Services;

// Gives freed seats to the people waiting, in the order they joined. Always called while
// the caller already holds the class row lock, so the seat count cannot change under it.
public class WaitlistOffers(AdmissionSettings settings, Notices notices)
{
    public async Task<int> OfferUnderLockAsync(IDbConnection connection, IDbTransaction transaction, Guid classId, int totalSeats)
    {
        // Nobody waiting is the usual case, and a class that takes no applications offers
        // no seats either. The line is kept and moves again when the class opens.
        var lineMoves = await connection.ExecuteScalarAsync<bool>($"""
            select exists (select 1 from waitlist_entries where admission_class_id = @classId and status = 'WAITING')
                   and {AdmissionWindow.IsOpenSql}
              from admission_classes c left join admission_sessions s on s.id = c.session_id
             where c.id = @classId
            """, new { classId }, transaction);
        if (!lineMoves) return 0;

        // A hold whose time passed may still say HELD in its row. Mark it first: otherwise
        // the unique index refuses a new hold for the same student, and the whole line of
        // this class would stand still.
        await connection.ExecuteAsync("""
            update seat_holds set status = 'EXPIRED', expired_at = clock_timestamp()
             where admission_class_id = @classId and status = 'HELD' and expires_at <= clock_timestamp()
            """, new { classId }, transaction);

        var taken = await connection.ExecuteScalarAsync<long>("""
            select count(*) from seat_holds
             where admission_class_id = @classId
               and (status = 'CONFIRMED' or (status = 'HELD' and expires_at > clock_timestamp()))
            """, new { classId }, transaction);
        var free = totalSeats - (int)taken;

        var offered = 0;
        while (offered < free)
        {
            // The front of the line, oldest first.
            var next = (await connection.QueryAsync<(long Id, string StudentId)>("""
                select id, student_birth_registration_number from waitlist_entries
                 where admission_class_id = @classId and status = 'WAITING'
                 order by id
                 limit @count
                   for update
                """, new { classId, count = free - offered }, transaction)).ToList();
            if (next.Count == 0) break;

            foreach (var (entryId, studentId) in next)
            {
                // A person who already has a live seat in this class is skipped, their
                // place is closed, and the seat goes to the next one.
                if (await HasSeatAsync(connection, transaction, classId, studentId))
                {
                    await connection.ExecuteAsync("update waitlist_entries set status = 'LEFT' where id = @entryId", new { entryId }, transaction);
                    continue;
                }
                await OfferAsync(connection, transaction, classId, entryId, studentId);
                offered++;
            }
        }
        if (offered > 0) SeasonMetrics.AddOffers(offered);
        return offered;
    }

    private static Task<bool> HasSeatAsync(IDbConnection connection, IDbTransaction transaction, Guid classId, string studentId) =>
        connection.ExecuteScalarAsync<bool>("""
            select exists (select 1 from seat_holds where admission_class_id = @classId and student_birth_registration_number = @studentId
                             and (status = 'CONFIRMED' or (status = 'HELD' and expires_at > clock_timestamp())))
            """, new { classId, studentId }, transaction);

    private async Task OfferAsync(IDbConnection connection, IDbTransaction transaction, Guid classId, long entryId, string studentId)
    {
        var holdId = Guid.CreateVersion7();
        await connection.ExecuteAsync("""
            insert into seat_holds (id, admission_class_id, student_birth_registration_number, status, expires_at)
            values (@holdId, @classId, @studentId, 'HELD', date_trunc('second', clock_timestamp()) + make_interval(secs => @seconds))
            """, new { holdId, classId, studentId, seconds = settings.HoldDurationSeconds }, transaction);
        await connection.ExecuteAsync("""
            update waitlist_entries set status = 'OFFERED', offered_hold_id = @holdId, offered_at = clock_timestamp() where id = @entryId
            """, new { holdId, entryId }, transaction);
        await notices.AddAsync(connection, transaction, holdId, Notices.Offered);
    }
}

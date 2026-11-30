using System.Data;
using Dapper;
using Npgsql;
using SchoolAdmission.Api.Data;
using SchoolAdmission.Api.Domain;
using SchoolAdmission.Api.Errors;

namespace SchoolAdmission.Api.Services;

public record WaitlistPlace(long EntryId, Guid ClassId, string ClassName, string Status, int Position, Guid? OfferedHoldId);

public class WaitlistService(AdmissionDatabase database, WaitlistOffers offers, ILogger<WaitlistService> logger)
{
    // Join the line. Only when the class is really full: with a free seat, apply instead.
    public async Task<WaitlistPlace> JoinAsync(Guid classId, string studentId)
    {
        await using var connection = await database.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        await connection.ExecuteAsync("set local lock_timeout = '20s'", transaction: transaction);
        var locked = await connection.QuerySingleOrDefaultAsync<(int TotalSeats, bool WindowOpen, string ClassName)?>($"""
            select c.total_seats, {AdmissionWindow.IsOpenSql}, c.name
              from admission_classes c left join admission_sessions s on s.id = c.session_id
             where c.id = @classId
               for update of c
            """, new { classId }, transaction) ?? throw AdmissionRuleException.ClassNotFound();
        if (!locked.WindowOpen) throw AdmissionRuleException.SessionNotOpen();

        // People already waiting get freed seats first. Those offers stay even if this
        // person is refused below, so a refusal commits before it throws.
        await offers.OfferUnderLockAsync(connection, transaction, classId, locked.TotalSeats);

        var refusal = await WhyNotAsync(connection, transaction, classId, studentId, locked.TotalSeats);
        if (refusal is not null)
        {
            await transaction.CommitAsync();
            throw refusal;
        }

        var entryId = await connection.QuerySingleAsync<long>("""
            insert into waitlist_entries (admission_class_id, student_birth_registration_number) values (@classId, @studentId)
            returning id
            """, new { classId, studentId }, transaction);
        var position = await connection.ExecuteScalarAsync<long>(
            "select count(*) from waitlist_entries where admission_class_id = @classId and status = 'WAITING' and id <= @entryId",
            new { classId, entryId }, transaction);
        await transaction.CommitAsync();

        logger.LogInformation("Student {Student} joined the waiting list of class {ClassId}", StudentIdHeader.Masked(studentId), classId);
        return new WaitlistPlace(entryId, classId, locked.ClassName, "WAITING", (int)position, null);
    }

    private static async Task<AdmissionRuleException?> WhyNotAsync(IDbConnection connection, IDbTransaction transaction, Guid classId, string studentId, int totalSeats)
    {
        var active = await connection.ExecuteScalarAsync<Guid?>("""
            select id from seat_holds where admission_class_id = @classId and student_birth_registration_number = @studentId
               and (status = 'CONFIRMED' or (status = 'HELD' and expires_at > clock_timestamp()))
            """, new { classId, studentId }, transaction);
        if (active is not null) return AdmissionRuleException.AlreadyApplied(active);

        // The class lock is held, so nobody can join between this look and the insert.
        var waiting = await connection.ExecuteScalarAsync<bool>("""
            select exists (select 1 from waitlist_entries
                            where admission_class_id = @classId and student_birth_registration_number = @studentId and status = 'WAITING')
            """, new { classId, studentId }, transaction);
        if (waiting) return AdmissionRuleException.AlreadyWaiting();

        var taken = await connection.ExecuteScalarAsync<long>("""
            select count(*) from seat_holds where admission_class_id = @classId
               and (status = 'CONFIRMED' or (status = 'HELD' and expires_at > clock_timestamp()))
            """, new { classId }, transaction);
        return taken < totalSeats ? AdmissionRuleException.SeatsStillFree() : null;
    }

    public async Task LeaveAsync(Guid classId, string studentId)
    {
        await using var connection = await database.OpenConnectionAsync();
        await connection.ExecuteAsync("""
            update waitlist_entries set status = 'LEFT'
             where admission_class_id = @classId and student_birth_registration_number = @studentId and status = 'WAITING'
            """, new { classId, studentId });
    }

    // Also the "next request" that makes offers if the worker was asleep: before it
    // answers, it gives out any free seat in the classes this student waits for.
    public async Task<List<WaitlistPlace>> ListAsync(string studentId)
    {
        await using var connection = await database.OpenConnectionAsync();
        var classIds = (await connection.QueryAsync<Guid>("""
            select distinct admission_class_id from waitlist_entries where student_birth_registration_number = @studentId and status = 'WAITING'
            """, new { studentId })).ToList();
        foreach (var classId in classIds) await TryOfferForClassAsync(connection, classId);

        // An offer shows only while its seat is still held. After it is paid, cancelled or
        // out of time, the application itself tells the story.
        var rows = await connection.QueryAsync<WaitlistRow>("""
            select w.id as entry_id, w.admission_class_id as class_id, c.name as class_name, w.status, w.offered_hold_id,
                   (select count(*) from waitlist_entries ahead
                     where ahead.admission_class_id = w.admission_class_id and ahead.status = 'WAITING' and ahead.id <= w.id) as position
              from waitlist_entries w
              join admission_classes c on c.id = w.admission_class_id
              left join seat_holds h on h.id = w.offered_hold_id
             where w.student_birth_registration_number = @studentId
               and (w.status = 'WAITING' or (w.status = 'OFFERED' and h.status = 'HELD' and h.expires_at > clock_timestamp()))
             order by w.id desc
            """, new { studentId });
        return rows.Select(row => new WaitlistPlace(row.EntryId, row.ClassId, row.ClassName, row.Status, (int)row.Position, row.OfferedHoldId)).ToList();
    }

    // One class at a time, each in its own short transaction. A class that is busy or fails
    // is left for the next round, so it never stops the other classes.
    public async Task<int> TryOfferForClassAsync(NpgsqlConnection connection, Guid classId)
    {
        try
        {
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            await connection.ExecuteAsync("set local lock_timeout = '2s'", transaction: transaction);
            var totalSeats = await connection.QuerySingleOrDefaultAsync<int?>(
                "select total_seats from admission_classes where id = @classId for update", new { classId }, transaction);
            var offered = totalSeats is null ? 0 : await offers.OfferUnderLockAsync(connection, transaction, classId, totalSeats.Value);
            await transaction.CommitAsync();
            return offered;
        }
        catch (PostgresException error)
        {
            logger.LogWarning("Waiting list of class {ClassId} skipped this round: {SqlState}", classId, error.SqlState);
            return 0;
        }
    }

    private class WaitlistRow
    {
        public long EntryId { get; set; }
        public Guid ClassId { get; set; }
        public string ClassName { get; set; } = "";
        public string Status { get; set; } = "";
        public Guid? OfferedHoldId { get; set; }
        public long Position { get; set; }
    }
}

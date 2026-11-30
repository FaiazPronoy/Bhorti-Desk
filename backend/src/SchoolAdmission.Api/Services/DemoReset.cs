using Dapper;
using Npgsql;
using SchoolAdmission.Api.Configuration;

namespace SchoolAdmission.Api.Services;

// In a public demo, wipe everything people typed once a day, after midnight in Dhaka, and
// put back a small sample season. School office accounts stay. Only runs with DEMO_MODE=true.
public class DemoReset(NpgsqlDataSource dataSource, AdmissionSettings settings, ILogger<DemoReset> logger) : BackgroundService
{
    private const long ResetLockKey = 20261125;
    private static readonly TimeZoneInfo Dhaka = TimeZoneInfo.FindSystemTimeZoneById("Asia/Dhaka");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.DemoMode) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ResetIfNewDayAsync(DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Dhaka)));
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogWarning(error, "Demo reset check failed; it will try again");
            }
            await Task.Delay(TimeSpan.FromMinutes(10), stoppingToken);
        }
    }

    // True when this call did the reset. Safe with two backends: one takes the lock, and
    // the day is written down so the reset happens once. The very first day of a demo only
    // fills an empty database: turning DEMO_MODE on never deletes what is already there.
    public async Task<bool> ResetIfNewDayAsync(DateOnly today)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await connection.ExecuteAsync("select pg_advisory_xact_lock(@key)", new { key = ResetLockKey }, transaction);
        await connection.ExecuteAsync("create table if not exists demo_resets (day date primary key)", transaction: transaction);
        var day = today.ToDateTime(TimeOnly.MinValue);
        if (await connection.ExecuteScalarAsync<bool>("select exists (select 1 from demo_resets where day = @day)", new { day }, transaction)) return false;

        var firstDay = !await connection.ExecuteScalarAsync<bool>("select exists (select 1 from demo_resets)", transaction: transaction);
        if (!firstDay)
        {
            await connection.ExecuteAsync("""
                truncate notices, waitlist_entries, application_reviews, payments, application_documents, applicant_details,
                         seat_holds, class_rules, admission_classes, admission_sessions, students, guardians, otp_codes,
                         user_sessions, audit_log restart identity cascade
                """, transaction: transaction);
        }
        if (!await connection.ExecuteScalarAsync<bool>("select exists (select 1 from admission_classes)", transaction: transaction))
        {
            await AddSampleSeasonAsync(connection, transaction, today);
        }
        await connection.ExecuteAsync("insert into demo_resets (day) values (@day)", new { day }, transaction);
        await transaction.CommitAsync();
        logger.LogInformation("Demo data ready for {Day}", today);
        return !firstDay;
    }

    // An open season with four classes. One has few seats, so its waiting list is easy to try.
    private static async Task AddSampleSeasonAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, DateOnly today)
    {
        var sessionId = Guid.CreateVersion7();
        var schoolYear = today.Year + 1;
        await connection.ExecuteAsync("""
            insert into admission_sessions (id, academic_year, name, opens_at, closes_at, status)
            values (@sessionId, @schoolYear, @name, clock_timestamp() - interval '1 hour', clock_timestamp() + interval '30 days', 'PUBLISHED')
            """, new { sessionId, schoolYear, name = $"Admission {schoolYear}" }, transaction);

        var samples = new (string Name, int Seats, int Age, int Fee)[]
        {
            ("প্রথম শ্রেণি", 40, 6, 1500),
            ("তৃতীয় শ্রেণি", 30, 8, 1500),
            ("ষষ্ঠ শ্রেণি", 2, 11, 2000),
            ("নবম শ্রেণি", 25, 14, 2500),
        };
        foreach (var sample in samples)
        {
            var classId = Guid.CreateVersion7();
            await connection.ExecuteAsync(
                "insert into admission_classes (id, name, total_seats, session_id) values (@classId, @Name, @Seats, @sessionId)",
                new { classId, sample.Name, sample.Seats, sessionId }, transaction);
            await connection.ExecuteAsync("""
                insert into class_rules (admission_class_id, min_age, max_age, age_cutoff_date, fee_taka)
                values (@classId, @min, @max, @cutoff, @Fee)
                """, new { classId, min = sample.Age, max = sample.Age + 2, cutoff = new DateTime(schoolYear, 1, 1), sample.Fee }, transaction);
        }
    }
}

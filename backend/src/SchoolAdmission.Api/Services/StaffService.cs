using System.Text.RegularExpressions;
using Dapper;
using Npgsql;
using SchoolAdmission.Api.Auth;
using SchoolAdmission.Api.Configuration;
using SchoolAdmission.Api.Data;
using SchoolAdmission.Api.Errors;
using SchoolAdmission.Api.Security;

namespace SchoolAdmission.Api.Services;

public record NewStaffRequest(string? Email, string? FullName, string? Role, string? Password);

public record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

public record StaffResponse(Guid Id, string Email, string FullName, string Role, bool Disabled);

// School office accounts. Accounts are never deleted, so the audit log always has a name
// behind each action; a person who leaves is disabled.
public partial class StaffService(AdmissionDatabase database, AdmissionSettings settings)
{
    public const int MinPasswordLength = 12;
    private const int MaxPasswordLength = 200;

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailShape();

    public async Task<List<StaffResponse>> ListAsync()
    {
        await using var connection = await database.OpenConnectionAsync();
        return (await connection.QueryAsync<StaffResponse>(
            "select id, email, full_name, role, disabled from staff_users order by created_at, id")).ToList();
    }

    public async Task<StaffResponse> CreateAsync(CurrentUser admin, NewStaffRequest? request)
    {
        RefuseInDemo();
        var email = (request?.Email ?? "").Trim().ToLowerInvariant();
        var name = (request?.FullName ?? "").Trim();
        var role = (request?.Role ?? "").Trim().ToUpperInvariant();
        var errors = new Dictionary<string, string>();
        if (email.Length > 254 || !EmailShape().IsMatch(email)) errors["email"] = "staff.error.email";
        if (name.Length is < 2 or > 100 || name.Any(char.IsControl)) errors["fullName"] = "staff.error.name";
        if (role is not (StaffRole.Admin or StaffRole.Officer)) errors["role"] = "staff.error.role";
        if (!IsGoodPassword(request?.Password)) errors["password"] = "staff.error.password";
        if (errors.Count > 0) throw new FieldValidationException(errors);

        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        try
        {
            await connection.ExecuteAsync("""
                insert into staff_users (id, email, full_name, password_hash, role) values (@id, @email, @name, @hash, @role)
                """, new { id, email, name, hash = PasswordHasher.Hash(request!.Password!), role }, transaction);
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw AdmissionRuleException.StaffExists();
        }
        await AuditLog.WriteAsync(connection, transaction, admin, "STAFF_CREATED", "STAFF", id.ToString(), $"{email}, {role}");
        await transaction.CommitAsync();
        return new StaffResponse(id, email, name, role, false);
    }

    // Disabling signs the person out everywhere at once. Nobody can disable themselves, so
    // at least one admin always stays.
    public async Task<StaffResponse> SetDisabledAsync(CurrentUser admin, Guid id, bool disabled)
    {
        RefuseInDemo();
        if (id == admin.Id) throw AdmissionRuleException.NotAllowed();
        await using var connection = await database.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var changed = await connection.QuerySingleOrDefaultAsync<StaffResponse>("""
            update staff_users set disabled = @disabled where id = @id returning id, email, full_name, role, disabled
            """, new { id, disabled }, transaction) ?? throw AdmissionRuleException.StaffNotFound();
        if (disabled)
        {
            await connection.ExecuteAsync(
                "update user_sessions set revoked_at = clock_timestamp() where user_kind = 'STAFF' and user_id = @id and revoked_at is null", new { id }, transaction);
        }
        await AuditLog.WriteAsync(connection, transaction, admin, disabled ? "STAFF_DISABLED" : "STAFF_ENABLED", "STAFF", id.ToString(), changed.Email);
        await transaction.CommitAsync();
        return changed;
    }

    // Every other session of the same person ends, in case the old password was known.
    public async Task ChangePasswordAsync(CurrentUser staff, string currentTokenHash, ChangePasswordRequest? request)
    {
        RefuseInDemo();
        await using var connection = await database.OpenConnectionAsync();
        var stored = await connection.ExecuteScalarAsync<string?>("select password_hash from staff_users where id = @id", new { id = staff.Id });
        if (stored is null || !PasswordHasher.Verify(request?.CurrentPassword ?? "", stored)) throw AdmissionRuleException.PasswordWrong();
        if (!IsGoodPassword(request?.NewPassword)) throw new FieldValidationException(new() { ["newPassword"] = "staff.error.password" });

        await using var transaction = await connection.BeginTransactionAsync();
        await connection.ExecuteAsync("update staff_users set password_hash = @hash where id = @id",
            new { id = staff.Id, hash = PasswordHasher.Hash(request!.NewPassword!) }, transaction);
        await connection.ExecuteAsync("""
            update user_sessions set revoked_at = clock_timestamp()
             where user_kind = 'STAFF' and user_id = @id and token_hash <> @currentTokenHash and revoked_at is null
            """, new { id = staff.Id, currentTokenHash }, transaction);
        await AuditLog.WriteAsync(connection, transaction, staff, "PASSWORD_CHANGED", "STAFF", staff.Id.ToString());
        await transaction.CommitAsync();
    }

    private static bool IsGoodPassword(string? password) => password is { Length: >= MinPasswordLength and <= MaxPasswordLength };

    // The demo password is public. One visitor must not lock the others out.
    private void RefuseInDemo()
    {
        if (settings.DemoMode) throw AdmissionRuleException.DemoLocked();
    }
}

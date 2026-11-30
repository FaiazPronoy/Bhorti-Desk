using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Npgsql;
using SchoolAdmission.Api.Configuration;
using SchoolAdmission.Api.Tests.TestSupport;

namespace SchoolAdmission.Api.Tests;

// School office accounts, sign-in codes under pressure, and unsafe settings.
public class StaffAndSafetyTests
{
    private const string AdminEmail = "admin@school.test";
    private const string AdminPassword = "correct horse battery";
    private const string OfficerPassword = "another long password";

    private static AdmissionApiFactory Api(bool demoMode = false) => new(adminEmail: AdminEmail, adminPassword: AdminPassword, signInRequired: true, demoMode: demoMode);

    private static async Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password) =>
        await client.PostAsJsonAsync("/auth/staff/login", new { email, password });

    private static async Task<HttpClient> SignInAsync(AdmissionApiFactory api, string email, string password)
    {
        var client = api.CreateAnonymousClient();
        client.DefaultRequestHeaders.Add("X-Bhorti-Request", "1");
        var login = await LoginAsync(client, email, password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        client.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie").First().Split(';')[0]);
        return client;
    }

    private static async Task<string> AddOfficerAsync(HttpClient admin)
    {
        var created = await admin.PostAsJsonAsync("/office/staff", new { email = "officer@school.test", fullName = "Office Helper", role = "OFFICER", password = OfficerPassword });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    }

    [Fact]
    public async Task An_officer_reviews_and_reads_reports_but_cannot_change_the_setup()
    {
        await using var api = Api();
        var admin = await SignInAsync(api, AdminEmail, AdminPassword);
        await AddOfficerAsync(admin);
        var officer = await SignInAsync(api, "officer@school.test", OfficerPassword);

        foreach (var path in new[] { "/office/applications", "/office/reports", "/office/classes", "/office/sessions" })
        {
            Assert.Equal(HttpStatusCode.OK, (await officer.GetAsync(path)).StatusCode);
        }
        foreach (var path in new[] { "/office/audit", "/office/audit.csv", "/office/staff" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await officer.GetAsync(path)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await officer.PostAsJsonAsync("/classes", new { name = "Class 6", totalSeats = 10 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await officer.PostAsJsonAsync("/office/staff", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync("/classes", new { name = "Class 6", totalSeats = 10 })).StatusCode);
    }

    [Fact]
    public async Task Disabling_an_account_signs_it_out_at_once_and_it_cannot_sign_in_again()
    {
        await using var api = Api();
        var admin = await SignInAsync(api, AdminEmail, AdminPassword);
        var officerId = await AddOfficerAsync(admin);
        var officer = await SignInAsync(api, "officer@school.test", OfficerPassword);

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/office/staff/{officerId}/disable", null)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await officer.GetAsync("/office/reports")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(api.CreateAnonymousClient(), "officer@school.test", OfficerPassword)).StatusCode);

        // Enabled again, the old session stays ended; signing in works.
        await admin.PostAsync($"/office/staff/{officerId}/enable", null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await officer.GetAsync("/office/reports")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(api.CreateAnonymousClient(), "officer@school.test", OfficerPassword)).StatusCode);
    }

    [Fact]
    public async Task An_admin_cannot_disable_themselves_or_reuse_an_email()
    {
        await using var api = Api();
        var admin = await SignInAsync(api, AdminEmail, AdminPassword);
        var own = (await ApiCalls.GetJsonAsync(admin, "/auth/me")).GetProperty("id").GetString();

        Assert.Equal("NOT_ALLOWED", await ApiCalls.ErrorCodeAsync(await admin.PostAsync($"/office/staff/{own}/disable", null)));
        var again = await admin.PostAsJsonAsync("/office/staff", new { email = AdminEmail.ToUpperInvariant(), fullName = "Copy", role = "ADMIN", password = OfficerPassword });
        Assert.Equal("STAFF_EXISTS", await ApiCalls.ErrorCodeAsync(again));

        var bad = await admin.PostAsJsonAsync("/office/staff", new { email = "not an email", fullName = "", role = "BOSS", password = "short" });
        var fields = (await bad.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("fieldErrors");
        Assert.Equal(["email", "fullName", "password", "role"], fields.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Changing_the_password_ends_every_other_session()
    {
        await using var api = Api();
        var here = await SignInAsync(api, AdminEmail, AdminPassword);
        var elsewhere = await SignInAsync(api, AdminEmail, AdminPassword);

        Assert.Equal("PASSWORD_WRONG", await ApiCalls.ErrorCodeAsync(await here.PostAsJsonAsync("/auth/staff/password", new { currentPassword = "wrong", newPassword = OfficerPassword })));
        Assert.Equal(HttpStatusCode.NoContent, (await here.PostAsJsonAsync("/auth/staff/password", new { currentPassword = AdminPassword, newPassword = OfficerPassword })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await here.GetAsync("/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await elsewhere.GetAsync("/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(api.CreateAnonymousClient(), AdminEmail, AdminPassword)).StatusCode);
    }

    [Fact]
    public async Task Accounts_cannot_be_changed_in_the_public_demo()
    {
        await using var api = Api(demoMode: true);
        var admin = await SignInAsync(api, AdminEmail, AdminPassword);

        Assert.Equal("DEMO_LOCKED", await ApiCalls.ErrorCodeAsync(await admin.PostAsJsonAsync("/auth/staff/password", new { currentPassword = AdminPassword, newPassword = OfficerPassword })));
        Assert.Equal("DEMO_LOCKED", await ApiCalls.ErrorCodeAsync(await admin.PostAsJsonAsync("/office/staff", new { email = "a@b.cd", fullName = "Visitor", role = "ADMIN", password = OfficerPassword })));
    }

    [Fact]
    public async Task Guesses_sent_at_the_same_moment_get_five_tries_together()
    {
        await using var api = new AdmissionApiFactory();
        var client = api.CreateAnonymousClient();
        const string phone = "01712345678";
        await client.PostAsJsonAsync("/auth/otp/request", new { phone });
        var code = api.Sms.LastCodeFor(phone);
        var wrong = code == "000000" ? "111111" : "000000";

        await Task.WhenAll(Enumerable.Range(0, 30).Select(_ => client.PostAsJsonAsync("/auth/otp/verify", new { phone, code = wrong })));

        Assert.Equal("OTP_WRONG", await ApiCalls.ErrorCodeAsync(await client.PostAsJsonAsync("/auth/otp/verify", new { phone, code })));
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("select max(attempts) from otp_codes", connection);
        Assert.Equal(5, await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Codes_asked_for_at_the_same_moment_send_one()
    {
        await using var api = new AdmissionApiFactory();
        var client = api.CreateAnonymousClient();

        var answers = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => client.PostAsJsonAsync("/auth/otp/request", new { phone = "01712345678" })));

        Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.Accepted);
        Assert.Equal(11, answers.Count(answer => answer.StatusCode == HttpStatusCode.TooManyRequests));
    }

    [Fact]
    public async Task An_older_code_stops_working_once_a_newer_one_was_used()
    {
        await using var api = new AdmissionApiFactory();
        var client = api.CreateAnonymousClient();
        const string phone = "01712345678";
        await client.PostAsJsonAsync("/auth/otp/request", new { phone });
        var older = api.Sms.LastCodeFor(phone);
        await using (var connection = new NpgsqlConnection(api.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("update otp_codes set created_at = created_at - interval '2 minutes'", connection);
            await command.ExecuteNonQueryAsync();
        }
        await client.PostAsJsonAsync("/auth/otp/request", new { phone });
        var newer = api.Sms.LastCodeFor(phone);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/auth/otp/verify", new { phone, code = newer })).StatusCode);

        Assert.Equal("OTP_WRONG", await ApiCalls.ErrorCodeAsync(await api.CreateAnonymousClient().PostAsJsonAsync("/auth/otp/verify", new { phone, code = older })));
    }

    [Theory]
    [InlineData("PAYMENT_SANDBOX_SECRET")]
    [InlineData("SLIP_SECRET")]
    [InlineData("ADMIN_PASSWORD")]
    public void A_real_deployment_refuses_to_start_with_a_public_default(string unsafeSetting)
    {
        var values = new Dictionary<string, string?>
        {
            ["DATABASE_CONNECTION_STRING"] = "Host=x",
            ["SIGN_IN_REQUIRED"] = "true",
            ["COOKIE_SECURE"] = "true",
            ["PAYMENT_SANDBOX_SECRET"] = "a real secret",
            ["SLIP_SECRET"] = "another real secret",
            ["ADMIN_PASSWORD"] = "a real long password",
        };
        Assert.True(AdmissionSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(values).Build()).SignInRequired);

        values[unsafeSetting] = unsafeSetting == "ADMIN_PASSWORD" ? AdmissionSettings.DefaultLocalPassword : null;
        Assert.Throws<InvalidOperationException>(() => AdmissionSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(values).Build()));
    }

    [Theory]
    [InlineData("https://bhorti.example.org/", "https://bhorti.example.org")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("", null)]
    public void The_public_address_must_be_a_web_address(string given, string? expected)
    {
        var values = new Dictionary<string, string?> { ["DATABASE_CONNECTION_STRING"] = "Host=x", ["PUBLIC_APP_URL"] = given };
        Assert.Equal(expected, AdmissionSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(values).Build()).PublicAppUrl);
    }

    [Fact]
    public async Task A_student_who_never_applied_can_be_removed_and_one_who_applied_cannot()
    {
        await using var api = new AdmissionApiFactory(signInRequired: true);
        var classId = await ApiCalls.CreateClassAsync(api.CreateSignedInClient(), 3);
        var client = api.CreateAnonymousClient();
        client.DefaultRequestHeaders.Add("X-Bhorti-Request", "1");
        await client.PostAsJsonAsync("/auth/otp/request", new { phone = "01712345678" });
        var verify = await client.PostAsJsonAsync("/auth/otp/verify", new { phone = "01712345678", code = api.Sms.LastCodeFor("01712345678") });
        client.DefaultRequestHeaders.Add("Cookie", verify.Headers.GetValues("Set-Cookie").First().Split(';')[0]);

        async Task<string> AddAsync(string brn)
        {
            var added = await client.PostAsJsonAsync("/me/students", new { birthRegistrationNumber = brn, fullName = "Ayesha Rahman", dateOfBirth = "2016-03-14", gender = "FEMALE" });
            return (await added.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        }
        var typo = await AddAsync("20160123456789012");
        var applied = await AddAsync("20160123456789013");
        await ApiCalls.ApplyAndGetHoldIdAsync(client, classId, "20160123456789013");

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/me/students/{typo}")).StatusCode);
        Assert.Equal("STUDENT_IN_USE", await ApiCalls.ErrorCodeAsync(await client.DeleteAsync($"/me/students/{applied}")));
        Assert.Single((await ApiCalls.GetJsonAsync(client, "/me/students")).EnumerateArray());
    }
}

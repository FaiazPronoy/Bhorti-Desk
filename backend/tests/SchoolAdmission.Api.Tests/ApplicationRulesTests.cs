using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SchoolAdmission.Api.Tests.TestSupport;

namespace SchoolAdmission.Api.Tests;

// What an application needs before the fee, before the office decides, and after.
public class ApplicationRulesTests
{
    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, string student, string? key = null, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        request.Headers.Add("X-Student-Id", student);
        if (key is not null) request.Headers.Add("Idempotency-Key", key);
        return client.SendAsync(request);
    }

    private static readonly object OtherDetails = new
    {
        studentNameBn = "রহিম উদ্দিন",
        studentNameEn = "Rahim Uddin",
        dateOfBirth = "2015-05-01",
        guardianName = "Karim Uddin",
        guardianPhone = "01812345678",
    };

    private static async Task<(HttpClient Client, HttpClient Staff, string ClassId, string HoldId, string Student)> HoldAsync(AdmissionApiFactory api, int fee = 1500)
    {
        var client = api.CreateAnonymousClient();
        var staff = api.CreateSignedInClient();
        var classId = await ApiCalls.CreateClassAsync(client, 3);
        await staff.PutAsJsonAsync($"/office/classes/{classId}/rules", new { feeTaka = fee });
        var student = ApiCalls.NewStudentId();
        return (client, staff, classId, await ApiCalls.ApplyAndGetHoldIdAsync(client, classId, student), student);
    }

    [Fact]
    public async Task The_fee_cannot_be_paid_before_the_details_are_saved()
    {
        await using var api = new AdmissionApiFactory();
        var (client, _, _, holdId, student) = await HoldAsync(api);

        var early = await SendAsync(client, HttpMethod.Post, $"/applications/{holdId}/payments", student, "key-early");
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Equal("DETAILS_REQUIRED", await ApiCalls.ErrorCodeAsync(early));

        await ApiCalls.SaveDetailsAsync(client, holdId, student);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Post, $"/applications/{holdId}/payments", student, "key-after")).StatusCode);
    }

    [Fact]
    public async Task Details_and_documents_can_be_fixed_after_paying_until_the_office_decides()
    {
        await using var api = new AdmissionApiFactory();
        var (client, staff, _, holdId, student) = await HoldAsync(api, fee: 0);
        await ApiCalls.ConfirmAsync(client, holdId, student);

        // A confirmed application with nothing filled in can still be completed.
        await ApiCalls.SaveDetailsAsync(client, holdId, student);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Put, $"/applications/{holdId}/applicant", student, body: OtherDetails)).StatusCode);
        await ApiCalls.UploadDocumentsAsync(client, holdId, student);

        Assert.Equal(HttpStatusCode.OK, (await staff.PostAsync($"/office/applications/{holdId}/verify", null)).StatusCode);

        var late = await SendAsync(client, HttpMethod.Put, $"/applications/{holdId}/applicant", student, body: OtherDetails);
        Assert.Equal("ALREADY_REVIEWED", await ApiCalls.ErrorCodeAsync(late));
    }

    [Fact]
    public async Task The_office_cannot_verify_an_incomplete_application()
    {
        await using var api = new AdmissionApiFactory();
        var (client, staff, _, holdId, student) = await HoldAsync(api, fee: 0);
        await ApiCalls.ConfirmAsync(client, holdId, student);

        Assert.Equal("APPLICATION_INCOMPLETE", await ApiCalls.ErrorCodeAsync(await staff.PostAsync($"/office/applications/{holdId}/verify", null)));
        await ApiCalls.SaveDetailsAsync(client, holdId, student);
        Assert.Equal("APPLICATION_INCOMPLETE", await ApiCalls.ErrorCodeAsync(await staff.PostAsync($"/office/applications/{holdId}/verify", null)));
        await ApiCalls.UploadDocumentsAsync(client, holdId, student);
        Assert.Equal(HttpStatusCode.OK, (await staff.PostAsync($"/office/applications/{holdId}/verify", null)).StatusCode);
    }

    [Fact]
    public async Task The_longest_waiting_application_is_first_in_the_review_list()
    {
        await using var api = new AdmissionApiFactory();
        var (client, staff, classId, firstHold, firstStudent) = await HoldAsync(api, fee: 0);
        var secondStudent = ApiCalls.NewStudentId();
        var secondHold = await ApiCalls.ApplyAndGetHoldIdAsync(client, classId, secondStudent);
        await ApiCalls.ConfirmAsync(client, firstHold, firstStudent);
        await ApiCalls.ConfirmAsync(client, secondHold, secondStudent);

        var list = await ApiCalls.GetJsonAsync(staff, "/office/applications");

        Assert.Equal([firstHold, secondHold], list.EnumerateArray().Select(item => item.GetProperty("holdId").GetString()!));
    }

    [Fact]
    public async Task With_sign_in_on_a_fee_cannot_be_skipped_through_the_confirm_endpoint()
    {
        await using var api = new AdmissionApiFactory(signInRequired: true);
        var client = api.CreateSignedInClient();
        var feeClass = await ApiCalls.CreateClassAsync(client, 3);
        var freeClass = await ApiCalls.CreateClassAsync(client, 3, "Class 7");
        await client.PutAsJsonAsync($"/office/classes/{feeClass}/rules", new { feeTaka = 1500 });
        var student = ApiCalls.NewStudentId();
        var feeHold = await ApiCalls.ApplyAndGetHoldIdAsync(client, feeClass, student);
        var freeHold = await ApiCalls.ApplyAndGetHoldIdAsync(client, freeClass, student);

        Assert.Equal("PAYMENT_REQUIRED", await ApiCalls.ErrorCodeAsync(await ApiCalls.ConfirmAsync(client, feeHold, student)));
        Assert.Equal("DETAILS_REQUIRED", await ApiCalls.ErrorCodeAsync(await ApiCalls.ConfirmAsync(client, freeHold, student)));
        await ApiCalls.SaveDetailsAsync(client, freeHold, student);
        Assert.Equal(HttpStatusCode.OK, (await ApiCalls.ConfirmAsync(client, freeHold, student)).StatusCode);

        // Someone else's hold still answers the way the contract says.
        Assert.Equal("HOLD_NOT_OWNED", await ApiCalls.ErrorCodeAsync(await ApiCalls.ConfirmAsync(client, feeHold, ApiCalls.NewStudentId())));
    }

    [Fact]
    public async Task On_default_settings_confirm_still_answers_as_the_original_contract_says()
    {
        await using var api = new AdmissionApiFactory();
        var (client, _, _, holdId, student) = await HoldAsync(api);

        Assert.Equal(HttpStatusCode.OK, (await ApiCalls.ConfirmAsync(client, holdId, student)).StatusCode);
    }

    [Fact]
    public async Task The_public_class_list_says_when_a_class_takes_applications()
    {
        await using var api = new AdmissionApiFactory();
        var client = api.CreateAnonymousClient();
        var staff = api.CreateSignedInClient();
        var open = await ApiCalls.CreateClassAsync(client, 3, "open");
        var closed = await ApiCalls.CreateClassAsync(client, 3, "closed");
        var upcoming = await ApiCalls.CreateClassAsync(client, 3, "upcoming");
        await staff.PostAsync($"/office/classes/{closed}/close", null);
        var now = DateTimeOffset.UtcNow;
        var created = await staff.PostAsJsonAsync("/office/sessions", new { academicYear = 2027, name = "Admission 2027", opensAt = now.AddDays(1), closesAt = now.AddDays(2) });
        var sessionId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        await staff.PostAsJsonAsync($"/office/sessions/{sessionId}/classes", new { classId = upcoming });

        async Task<string?> WindowOfAsync(string classId) => (await ApiCalls.GetJsonAsync(client, "/season/class-rules")).EnumerateArray()
            .Single(item => item.GetProperty("classId").GetString() == classId).GetProperty("window").GetString();

        Assert.Equal("OPEN", await WindowOfAsync(open));
        Assert.Equal("CLOSED", await WindowOfAsync(closed));
        Assert.Equal("UPCOMING", await WindowOfAsync(upcoming));
        await staff.PostAsync($"/office/sessions/{sessionId}/close", null);
        Assert.Equal("ENDED", await WindowOfAsync(upcoming));

        // Taken out of the session, the class is on its own again.
        Assert.Equal(HttpStatusCode.OK, (await staff.DeleteAsync($"/office/sessions/{sessionId}/classes/{upcoming}")).StatusCode);
        Assert.Equal("OPEN", await WindowOfAsync(upcoming));
    }

    [Fact]
    public async Task Applying_and_paying_each_leave_a_notice()
    {
        await using var api = new AdmissionApiFactory(workerSeconds: 0);
        var (client, _, _, holdId, student) = await HoldAsync(api, fee: 0);
        await ApiCalls.ConfirmAsync(client, holdId, student);

        var notices = await (await SendAsync(client, HttpMethod.Get, "/me/notices", student)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(["PAID", "HELD"], notices.EnumerateArray().Select(notice => notice.GetProperty("kind").GetString()!));
    }
}

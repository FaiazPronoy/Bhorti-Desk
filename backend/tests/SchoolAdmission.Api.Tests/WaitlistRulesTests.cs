using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SchoolAdmission.Api.Services;
using SchoolAdmission.Api.Tests.TestSupport;

namespace SchoolAdmission.Api.Tests;

// When the line moves, when it must not, and what keeps one class from stopping another.
public class WaitlistRulesTests
{
    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, string student)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-Student-Id", student);
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> JoinAsync(HttpClient client, string classId, string student) =>
        SendAsync(client, HttpMethod.Post, $"/classes/{classId}/waitlist", student);

    private static async Task<JsonElement[]> MyPlacesAsync(HttpClient client, string student)
    {
        var response = await SendAsync(client, HttpMethod.Get, "/me/waitlist", student);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToArray();
    }

    private static string? StatusOf(JsonElement[] places) => Assert.Single(places).GetProperty("status").GetString();

    private static async Task<object?> SqlAsync(AdmissionApiFactory api, string sql, string classId, string student = "")
    {
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("classId", Guid.Parse(classId));
        command.Parameters.AddWithValue("student", student);
        return await command.ExecuteScalarAsync();
    }

    private static SeasonWorker Worker(AdmissionApiFactory api) => ActivatorUtilities.CreateInstance<SeasonWorker>(api.Services);

    // A class of one seat that is held, with the given people waiting in order.
    private static async Task<(string ClassId, string HoldId, string Holder)> FullClassAsync(HttpClient client, params string[] line)
    {
        var classId = await ApiCalls.CreateClassAsync(client, 1);
        var holder = ApiCalls.NewStudentId();
        var holdId = await ApiCalls.ApplyAndGetHoldIdAsync(client, classId, holder);
        foreach (var student in line) Assert.Equal(HttpStatusCode.Created, (await JoinAsync(client, classId, student)).StatusCode);
        return (classId, holdId, holder);
    }

    [Fact]
    public async Task A_student_whose_own_old_hold_ran_out_can_still_be_offered_a_seat()
    {
        await using var api = new AdmissionApiFactory(workerSeconds: 0);
        var client = api.CreateAnonymousClient();
        var student = ApiCalls.NewStudentId();
        var classId = await ApiCalls.CreateClassAsync(client, 2);
        await ApiCalls.ApplyAndGetHoldIdAsync(client, classId, student);
        var holder = ApiCalls.NewStudentId();
        var holderHold = await ApiCalls.ApplyAndGetHoldIdAsync(client, classId, holder);

        // The student's hold runs out while the class is full without it, so the student
        // joins the line. The old row still says HELD in the table.
        await SqlAsync(api, "update admission_classes set total_seats = 1 where id = @classId or @student = ''", classId, "x");
        await SqlAsync(api, "update seat_holds set expires_at = clock_timestamp() - interval '1 minute' where admission_class_id = @classId and student_birth_registration_number = @student", classId, student);
        Assert.Equal(HttpStatusCode.Created, (await JoinAsync(client, classId, student)).StatusCode);

        // A second class with its own line, to see that one class never stops another.
        var otherWaiting = ApiCalls.NewStudentId();
        var other = await FullClassAsync(client, otherWaiting);

        await ApiCalls.CancelAsync(client, holderHold, holder);
        await ApiCalls.CancelAsync(client, other.HoldId, other.Holder);

        Assert.Equal(2, await Worker(api).RunOnceAsync());
        Assert.Equal("OFFERED", StatusOf(await MyPlacesAsync(client, student)));
        Assert.Equal("OFFERED", StatusOf(await MyPlacesAsync(client, otherWaiting)));
    }

    [Fact]
    public async Task A_closed_class_takes_nobody_into_the_line_and_offers_nothing_until_it_reopens()
    {
        await using var api = new AdmissionApiFactory(workerSeconds: 0);
        var client = api.CreateAnonymousClient();
        var staff = api.CreateSignedInClient();
        var waiting = ApiCalls.NewStudentId();
        var (classId, holdId, holder) = await FullClassAsync(client, waiting);

        Assert.Equal(HttpStatusCode.OK, (await staff.PostAsync($"/office/classes/{classId}/close", null)).StatusCode);
        Assert.Equal("SESSION_NOT_OPEN", await ApiCalls.ErrorCodeAsync(await JoinAsync(client, classId, ApiCalls.NewStudentId())));

        await ApiCalls.CancelAsync(client, holdId, holder);
        Assert.Equal(0, await Worker(api).RunOnceAsync());
        Assert.Equal("WAITING", StatusOf(await MyPlacesAsync(client, waiting)));

        // The place is kept: reopening the class lets the offer go out.
        Assert.Equal(HttpStatusCode.OK, (await staff.PostAsync($"/office/classes/{classId}/reopen", null)).StatusCode);
        Assert.Equal(1, await Worker(api).RunOnceAsync());
    }

    [Fact]
    public async Task A_closed_session_makes_no_offers()
    {
        await using var api = new AdmissionApiFactory(workerSeconds: 0);
        var client = api.CreateAnonymousClient();
        var staff = api.CreateSignedInClient();
        var (classId, holdId, holder) = await FullClassAsync(client, ApiCalls.NewStudentId());
        var now = DateTimeOffset.UtcNow;
        var created = await staff.PostAsJsonAsync("/office/sessions", new { academicYear = 2027, name = "Admission 2027", opensAt = now.AddHours(-2), closesAt = now.AddHours(1) });
        var sessionId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        await staff.PostAsync($"/office/sessions/{sessionId}/publish", null);
        await staff.PostAsJsonAsync($"/office/sessions/{sessionId}/classes", new { classId });
        await staff.PostAsync($"/office/sessions/{sessionId}/close", null);

        await ApiCalls.CancelAsync(client, holdId, holder);

        Assert.Equal(0, await Worker(api).RunOnceAsync());
    }

    [Fact]
    public async Task More_seats_in_a_closed_class_are_not_offered_by_an_edit()
    {
        await using var api = new AdmissionApiFactory(workerSeconds: 0);
        var client = api.CreateAnonymousClient();
        var staff = api.CreateSignedInClient();
        var waiting = ApiCalls.NewStudentId();
        var (classId, _, _) = await FullClassAsync(client, waiting);
        await staff.PostAsync($"/office/classes/{classId}/close", null);

        Assert.Equal(HttpStatusCode.OK, (await staff.PutAsJsonAsync($"/office/classes/{classId}", new { name = "Class 6", totalSeats = 5 })).StatusCode);

        Assert.Equal("WAITING", StatusOf(await MyPlacesAsync(client, waiting)));
    }

    [Fact]
    public async Task An_offer_that_ran_out_leaves_the_list_and_goes_to_the_next_person()
    {
        await using var api = new AdmissionApiFactory(workerSeconds: 0);
        var client = api.CreateAnonymousClient();
        var first = ApiCalls.NewStudentId();
        var second = ApiCalls.NewStudentId();
        var (classId, holdId, holder) = await FullClassAsync(client, first, second);
        await ApiCalls.CancelAsync(client, holdId, holder);
        Assert.Equal(1, await Worker(api).RunOnceAsync());

        await SqlAsync(api, "update seat_holds set expires_at = clock_timestamp() - interval '1 minute' where admission_class_id = @classId and status = 'HELD' and @student = ''", classId);
        Assert.Equal(1, await Worker(api).RunOnceAsync());

        Assert.Empty(await MyPlacesAsync(client, first));
        Assert.Equal("OFFERED", StatusOf(await MyPlacesAsync(client, second)));
    }

    [Fact]
    public async Task An_offer_made_while_someone_applies_is_kept_when_that_person_is_refused()
    {
        await using var api = new AdmissionApiFactory(workerSeconds: 0);
        var client = api.CreateAnonymousClient();
        var waiting = ApiCalls.NewStudentId();
        var (classId, holdId, holder) = await FullClassAsync(client, waiting);
        await ApiCalls.CancelAsync(client, holdId, holder);

        // The one person in line takes the one seat, so the newcomer finds the class full.
        Assert.Equal("CLASS_FULL", await ApiCalls.ErrorCodeAsync(await ApiCalls.ApplyAsync(client, classId, ApiCalls.NewStudentId())));

        // Read from the table, because asking the API would make the offer by itself.
        Assert.Equal("OFFERED", await SqlAsync(api, "select status from waitlist_entries where admission_class_id = @classId and student_birth_registration_number = @student", classId, waiting));
    }

    [Fact]
    public async Task An_offer_made_while_someone_joins_is_kept_when_that_person_is_refused()
    {
        await using var api = new AdmissionApiFactory(workerSeconds: 0);
        var client = api.CreateAnonymousClient();
        var waiting = ApiCalls.NewStudentId();
        var (classId, _, holder) = await FullClassAsync(client, waiting);
        await SqlAsync(api, "update admission_classes set total_seats = 2 where id = @classId and @student = ''", classId);

        Assert.Equal("ALREADY_APPLIED", await ApiCalls.ErrorCodeAsync(await JoinAsync(client, classId, holder)));

        Assert.Equal("OFFERED", await SqlAsync(api, "select status from waitlist_entries where admission_class_id = @classId and student_birth_registration_number = @student", classId, waiting));
    }

    [Fact]
    public async Task Leaving_the_line_moves_everyone_behind_up_by_one()
    {
        await using var api = new AdmissionApiFactory(workerSeconds: 0);
        var client = api.CreateAnonymousClient();
        var first = ApiCalls.NewStudentId();
        var second = ApiCalls.NewStudentId();
        var (classId, _, _) = await FullClassAsync(client, first, second);

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(client, HttpMethod.Delete, $"/classes/{classId}/waitlist", first)).StatusCode);

        Assert.Empty(await MyPlacesAsync(client, first));
        Assert.Equal(1, Assert.Single(await MyPlacesAsync(client, second)).GetProperty("position").GetInt32());
        // Leaving is not for ever: the student may join again, at the end.
        Assert.Equal(HttpStatusCode.Created, (await JoinAsync(client, classId, first)).StatusCode);
        Assert.Equal(2, Assert.Single(await MyPlacesAsync(client, first)).GetProperty("position").GetInt32());
    }

    [Fact]
    public async Task Joining_while_seats_are_released_never_answers_with_a_server_error()
    {
        await using var api = new AdmissionApiFactory(workerSeconds: 0);
        var client = api.CreateAnonymousClient();
        const int seats = 12;
        var classId = await ApiCalls.CreateClassAsync(client, seats);
        var holders = new List<(string Student, string HoldId)>();
        for (var i = 0; i < seats; i++)
        {
            var student = ApiCalls.NewStudentId();
            holders.Add((student, await ApiCalls.ApplyAndGetHoldIdAsync(client, classId, student)));
        }

        var worker = Worker(api);
        var joins = Enumerable.Range(0, 40).Select(_ => JoinAsync(client, classId, ApiCalls.NewStudentId())).ToList();
        var cancels = holders.Select(holder => ApiCalls.CancelAsync(client, holder.HoldId, holder.Student)).ToList();
        await Task.WhenAll(joins.Concat(cancels).Cast<Task>().Append(worker.RunOnceAsync()));

        Assert.All(joins, join => Assert.True(join.Result.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict, $"answered {join.Result.StatusCode}"));
        Assert.Equal(0L, await SqlAsync(api, """
            select count(*) from admission_classes c where c.id = @classId and @student = ''
               and (select count(*) from seat_holds h where h.admission_class_id = c.id
                      and (h.status = 'CONFIRMED' or (h.status = 'HELD' and h.expires_at > clock_timestamp()))) > c.total_seats
            """, classId));
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SchoolAdmission.Api.Services;
using SchoolAdmission.Api.Tests.TestSupport;

namespace SchoolAdmission.Api.Tests;

public class DemoModeTests
{
    [Fact]
    public async Task The_sign_in_code_comes_back_only_in_demo_mode()
    {
        await using var normal = new AdmissionApiFactory();
        var plain = await normal.CreateAnonymousClient().PostAsJsonAsync("/auth/otp/request", new { phone = "01712345678" });
        Assert.Equal(HttpStatusCode.Accepted, plain.StatusCode);
        Assert.Empty(await plain.Content.ReadAsByteArrayAsync());

        await using var demo = new AdmissionApiFactory(demoMode: true);
        var shown = await demo.CreateAnonymousClient().PostAsJsonAsync("/auth/otp/request", new { phone = "01712345678" });
        Assert.Matches("^[0-9]{6}$", (await shown.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("demoCode").GetString()!);
    }

    [Fact]
    public async Task The_daily_reset_wipes_the_data_once_per_day()
    {
        await using var api = new AdmissionApiFactory(demoMode: true);
        var client = api.CreateAnonymousClient();
        var reset = api.Services.GetRequiredService<DemoReset>();
        // Days far ahead, so the check the app itself runs at start (for today) never counts
        // as one of these. The first makes sure the demo has begun.
        await reset.ResetIfNewDayAsync(new DateOnly(2098, 12, 31));
        var typed = await ApiCalls.CreateClassAsync(client, 3, "Typed by a visitor");

        var day = new DateOnly(2099, 1, 1);
        Assert.True(await reset.ResetIfNewDayAsync(day));
        Assert.False(await reset.ResetIfNewDayAsync(day));

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/classes/{typed}")).StatusCode);
        // The sample season is back, open, and ready to apply to.
        var classes = await ApiCalls.GetJsonAsync(client, "/classes");
        Assert.Equal(4, classes.GetArrayLength());
        var first = classes[0].GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.Created, (await ApiCalls.ApplyAsync(client, first, ApiCalls.NewStudentId())).StatusCode);
    }

    [Fact]
    public async Task Turning_demo_mode_on_never_deletes_what_is_already_there()
    {
        await using var normal = new AdmissionApiFactory();
        var classId = await ApiCalls.CreateClassAsync(normal.CreateAnonymousClient(), 3);

        await using var demo = new AdmissionApiFactory(connectionString: normal.ConnectionString, demoMode: true);
        var client = demo.CreateAnonymousClient();
        Assert.False(await demo.Services.GetRequiredService<DemoReset>().ResetIfNewDayAsync(DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6))));

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/classes/{classId}")).StatusCode);
    }
}

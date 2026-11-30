using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SchoolAdmission.Api.Auth;
using SchoolAdmission.Api.Errors;
using SchoolAdmission.Api.Security;
using SchoolAdmission.Api.Services;

namespace SchoolAdmission.Api.Controllers;

// School office accounts, for admins. Everyone can change their own password.
[ApiController]
public class StaffController(StaffService staff) : ControllerBase
{
    [HttpGet("office/staff")]
    public Task<List<StaffResponse>> List()
    {
        Access.Admin(HttpContext);
        return staff.ListAsync();
    }

    [HttpPost("office/staff")]
    public async Task<ActionResult<StaffResponse>> Create([FromBody] NewStaffRequest? request)
    {
        var created = await staff.CreateAsync(Access.Admin(HttpContext), request);
        return Created("/office/staff", created);
    }

    [HttpPost("office/staff/{staffId}/disable")]
    public Task<StaffResponse> Disable(string staffId) => staff.SetDisabledAsync(Access.Admin(HttpContext), ParseId(staffId), true);

    [HttpPost("office/staff/{staffId}/enable")]
    public Task<StaffResponse> Enable(string staffId) => staff.SetDisabledAsync(Access.Admin(HttpContext), ParseId(staffId), false);

    [HttpPost("auth/staff/password")]
    [EnableRateLimiting(RateLimits.SignIn)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest? request)
    {
        var user = Access.Staff(HttpContext);
        await staff.ChangePasswordAsync(user, Tokens.Sha256Hex(Request.Cookies[SessionCookie.CookieName] ?? ""), request);
        return NoContent();
    }

    private static Guid ParseId(string id) =>
        Guid.TryParse(id, out var parsed) ? parsed : throw AdmissionRuleException.StaffNotFound();
}

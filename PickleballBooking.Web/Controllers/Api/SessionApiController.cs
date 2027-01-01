using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using PickleballBooking.Web.Api;
using PickleballBooking.Web.Features.Bookings;

namespace PickleballBooking.Web.Controllers.Api;

[ApiController]
[Route("api/session")]
public sealed class SessionApiController(IAntiforgery antiforgery, TimeProvider timeProvider, BookingRules rules) : ControllerBase
{
    [HttpGet]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public ActionResult<SessionResponse> Get()
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        var today = SingaporeTime.Today(timeProvider);

        return new SessionResponse(
            User.Identity?.IsAuthenticated == true,
            User.Identity?.IsAuthenticated == true ? User.Identity.Name : null,
            tokens.HeaderName ?? ApiSecurity.AntiforgeryHeaderName,
            tokens.RequestToken ?? string.Empty,
            today,
            today.AddDays(14),
            rules.MaxCourts,
            rules.MaxHours);
    }
}

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using PickleballBooking.Web.Features.Frontend;

namespace PickleballBooking.Web.Controllers;

public sealed class AppController(FrontendAssetResolver assets) : Controller
{
    [HttpGet("/app")]
    [HttpGet("/")]
    [HttpGet("/Home")]
    [HttpGet("/Home/Index")]
    public IActionResult Index()
    {
        return View(assets.Resolve());
    }

    [Authorize]
    [HttpGet("/Bookings/Mine")]
    public IActionResult Mine()
    {
        return View("Index", assets.Resolve());
    }
}

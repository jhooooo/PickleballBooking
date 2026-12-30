using Microsoft.AspNetCore.Mvc;
using PickleballBooking.Web.Features.Frontend;

namespace PickleballBooking.Web.Controllers;

public sealed class AppController(FrontendAssetResolver assets) : Controller
{
    [HttpGet("/app")]
    [HttpGet("/")]
    public IActionResult Index()
    {
        return View(assets.Resolve());
    }
}

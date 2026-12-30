using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using PickleballBooking.Web.Models;

namespace PickleballBooking.Web.Controllers;

public class HomeController : Controller
{
    public IActionResult RateLimitNotice(int statusCode)
    {
        if (statusCode != StatusCodes.Status429TooManyRequests)
        {
            return new EmptyResult();
        }

        HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        return View();
    }

    public IActionResult Privacy()
    {
        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}

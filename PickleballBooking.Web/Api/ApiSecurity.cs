using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace PickleballBooking.Web.Api;

public static class ApiSecurity
{
    public const string PathPrefix = "/api";

    public const string AntiforgeryHeaderName = "X-CSRF-TOKEN";

    public static void ConfigureAntiforgery(AntiforgeryOptions options)
    {
        options.HeaderName = AntiforgeryHeaderName;
    }

    public static bool IsApiRequest(HttpRequest request)
    {
        return request.Path.StartsWithSegments(PathPrefix);
    }

    // API calls get a status code instead of a redirect to the Razor sign-in page.
    public static void ConfigureCookie(CookieAuthenticationOptions options)
    {
        var redirectToLogin = options.Events.OnRedirectToLogin;
        var redirectToAccessDenied = options.Events.OnRedirectToAccessDenied;

        options.Events.OnRedirectToLogin = context =>
        {
            if (IsApiRequest(context.Request))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            }

            return redirectToLogin(context);
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            if (IsApiRequest(context.Request))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            }

            return redirectToAccessDenied(context);
        };
    }
}

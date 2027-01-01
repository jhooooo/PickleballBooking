using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace PickleballBooking.Web.Api;

public static class ApiSecurity
{
    public const string PathPrefix = "/api";

    public const string McpPathPrefix = "/mcp";

    public const string AntiforgeryHeaderName = "X-CSRF-TOKEN";

    public static void ConfigureAntiforgery(AntiforgeryOptions options)
    {
        options.HeaderName = AntiforgeryHeaderName;
    }

    public static bool IsApiRequest(HttpRequest request)
    {
        return request.Path.StartsWithSegments(PathPrefix)
            || IsMcpRequest(request);
    }

    public static bool IsMcpRequest(HttpRequest request)
    {
        return request.Path.StartsWithSegments(McpPathPrefix);
    }

    // Unhandled machine endpoint errors return JSON, never the HTML error page or a stack trace.
    public static Task WriteServerError(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        return context.Response.WriteAsJsonAsync(
            new ApiError("server_error", "Something went wrong. Please try again."));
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

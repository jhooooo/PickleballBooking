using System.Collections.Immutable;
using System.Security.Claims;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using PickleballBooking.Web.Api;
using PickleballBooking.Web.Features.Mcp;
using PickleballBooking.Web.Models;

namespace PickleballBooking.Web.Controllers;

public sealed class McpOAuthController(
    UserManager<IdentityUser> userManager,
    IOpenIddictApplicationManager applicationManager,
    IOpenIddictAuthorizationManager authorizationManager,
    IOpenIddictTokenManager tokenManager,
    McpOAuthUrls urls) : Controller
{
    [Authorize]
    [HttpGet("/connect/authorize")]
    [EnableRateLimiting(McpOAuthConfiguration.AuthorizationRateLimitPolicy)]
    public async Task<IActionResult> Authorize()
    {
        var request = GetAuthorizationRequest();
        if (!await IsSupportedRequestAsync(request, HttpContext.RequestAborted))
        {
            return ForbidAuthorization(OpenIddictConstants.Errors.InvalidScope);
        }

        var application = await applicationManager.FindByClientIdAsync(
            request.ClientId!,
            HttpContext.RequestAborted);
        if (application is null)
        {
            return ForbidAuthorization(OpenIddictConstants.Errors.InvalidClient);
        }

        return View("McpConsent", new McpConsentViewModel(
            await applicationManager.GetDisplayNameAsync(application, HttpContext.RequestAborted)
                ?? McpOAuthConfiguration.ClientName,
            request.GetScopes().Contains(
                McpOAuthConfiguration.OfflineAccessScope,
                StringComparer.Ordinal),
            $"{Request.Path}{Request.QueryString}"));
    }

    [Authorize]
    [HttpPost("/connect/authorize")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(McpOAuthConfiguration.AuthorizationRateLimitPolicy)]
    public async Task<IActionResult> Authorize(string decision)
    {
        var request = GetAuthorizationRequest();
        if (!await IsSupportedRequestAsync(request, HttpContext.RequestAborted))
        {
            return ForbidAuthorization(OpenIddictConstants.Errors.InvalidScope);
        }

        if (string.Equals(decision, "deny", StringComparison.Ordinal))
        {
            return ForbidAuthorization(OpenIddictConstants.Errors.AccessDenied);
        }

        if (!string.Equals(decision, "allow", StringComparison.Ordinal))
        {
            return BadRequest(new ApiError("invalid_consent", "Choose Allow or Deny."));
        }

        var user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return ForbidAuthorization(OpenIddictConstants.Errors.AccessDenied);
        }

        var application = await applicationManager.FindByClientIdAsync(
            request.ClientId!,
            HttpContext.RequestAborted);
        if (application is null)
        {
            return ForbidAuthorization(OpenIddictConstants.Errors.InvalidClient);
        }

        var scopes = request.GetScopes().ToImmutableArray();
        var applicationId = await applicationManager.GetIdAsync(application, HttpContext.RequestAborted);
        if (string.IsNullOrWhiteSpace(applicationId))
        {
            throw new InvalidOperationException("The pre-registered MCP client has no database identifier.");
        }

        var identity = new ClaimsIdentity(
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
            OpenIddictConstants.Claims.Name,
            OpenIddictConstants.Claims.Role);
        identity.SetClaim(OpenIddictConstants.Claims.Subject, user.Id);
        identity.SetScopes(scopes);
        identity.SetResources(urls.Resource.AbsoluteUri);

        var authorization = await FindAuthorizationAsync(
            user.Id,
            applicationId,
            scopes,
            HttpContext.RequestAborted);
        authorization ??= await authorizationManager.CreateAsync(
            identity: identity,
            subject: user.Id,
            client: applicationId,
            type: OpenIddictConstants.AuthorizationTypes.Permanent,
            scopes: scopes,
            cancellationToken: HttpContext.RequestAborted);

        var authorizationId = await authorizationManager.GetIdAsync(
            authorization,
            HttpContext.RequestAborted);
        if (string.IsNullOrWhiteSpace(authorizationId))
        {
            throw new InvalidOperationException("The MCP authorization has no database identifier.");
        }

        identity.SetAuthorizationId(authorizationId);
        identity.SetDestinations(static claim =>
            claim.Type == OpenIddictConstants.Claims.Subject
                ? [OpenIddictConstants.Destinations.AccessToken]
                : []);

        return SignIn(
            new ClaimsPrincipal(identity),
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    [HttpPost("/connect/token")]
    [EnableRateLimiting(McpOAuthConfiguration.TokenRateLimitPolicy)]
    public async Task<IActionResult> ExchangeToken()
    {
        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The OpenIddict token request is unavailable.");
        if ((!request.IsAuthorizationCodeGrantType() && !request.IsRefreshTokenGrantType())
            || !HasNoConflictingResources(request.GetResources()))
        {
            return ForbidAuthorization(OpenIddictConstants.Errors.InvalidGrant);
        }

        var result = await HttpContext.AuthenticateAsync(
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        if (!result.Succeeded || result.Principal is null)
        {
            return ForbidAuthorization(OpenIddictConstants.Errors.InvalidGrant);
        }

        return SignIn(result.Principal, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    [Authorize]
    [HttpGet("/account/mcp-access")]
    public async Task<IActionResult> ManageAccess(CancellationToken cancellationToken)
    {
        var userId = GetCurrentUserId();
        var application = await applicationManager.FindByClientIdAsync(
            McpOAuthConfiguration.ClientId,
            cancellationToken);
        if (application is null)
        {
            return View("McpAccess", new McpAccessViewModel(false));
        }

        var applicationId = await applicationManager.GetIdAsync(application, cancellationToken);
        var authorizations = await FindUserAuthorizationsAsync(userId, applicationId, cancellationToken);
        return View("McpAccess", new McpAccessViewModel(authorizations.Count > 0));
    }

    [Authorize]
    [HttpPost("/account/mcp-access/revoke")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RevokeAccess(CancellationToken cancellationToken)
    {
        var userId = GetCurrentUserId();
        var application = await applicationManager.FindByClientIdAsync(
            McpOAuthConfiguration.ClientId,
            cancellationToken);
        if (application is not null)
        {
            var applicationId = await applicationManager.GetIdAsync(application, cancellationToken);
            var authorizations = await FindUserAuthorizationsAsync(userId, applicationId, cancellationToken);
            foreach (var authorization in authorizations)
            {
                var authorizationId = await authorizationManager.GetIdAsync(authorization, cancellationToken);
                await authorizationManager.TryRevokeAsync(authorization, cancellationToken);
                if (string.IsNullOrWhiteSpace(authorizationId))
                {
                    continue;
                }

                await foreach (var token in tokenManager.FindByAuthorizationIdAsync(
                    authorizationId,
                    cancellationToken))
                {
                    await tokenManager.TryRevokeAsync(token, cancellationToken);
                }
            }
        }

        return RedirectToAction(nameof(ManageAccess));
    }

    private OpenIddictRequest GetAuthorizationRequest()
    {
        return HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The OpenIddict authorization request is unavailable.");
    }

    private string GetCurrentUserId()
    {
        return userManager.GetUserId(User)
            ?? throw new InvalidOperationException("The signed-in Identity user has no identifier.");
    }

    private async Task<bool> IsSupportedRequestAsync(
        OpenIddictRequest request,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(request.ClientId, McpOAuthConfiguration.ClientId, StringComparison.Ordinal)
            || !request.IsAuthorizationCodeFlow()
            || !HasOnlySupportedResources(request.GetResources()))
        {
            return false;
        }

        var scopes = request.GetScopes().ToArray();
        return scopes.Contains(McpOAuthConfiguration.ApiScope, StringComparer.Ordinal)
            && scopes.All(scope =>
                string.Equals(scope, McpOAuthConfiguration.ApiScope, StringComparison.Ordinal)
                || string.Equals(scope, McpOAuthConfiguration.OfflineAccessScope, StringComparison.Ordinal))
            && await applicationManager.FindByClientIdAsync(
                McpOAuthConfiguration.ClientId,
                cancellationToken) is not null;
    }

    private bool HasOnlySupportedResources(IEnumerable<string> resources)
    {
        var requestedResources = resources.ToArray();
        return requestedResources.Length == 1
            && string.Equals(
                requestedResources[0],
                urls.Resource.AbsoluteUri,
                StringComparison.Ordinal);
    }

    private bool HasNoConflictingResources(IEnumerable<string> resources)
    {
        var requestedResources = resources.ToArray();
        return requestedResources.Length == 0
            || (requestedResources.Length == 1
                && string.Equals(
                    requestedResources[0],
                    urls.Resource.AbsoluteUri,
                    StringComparison.Ordinal));
    }

    private async Task<object?> FindAuthorizationAsync(
        string userId,
        string applicationId,
        ImmutableArray<string> scopes,
        CancellationToken cancellationToken)
    {
        await foreach (var authorization in authorizationManager.FindAsync(
            subject: userId,
            client: applicationId,
            status: OpenIddictConstants.Statuses.Valid,
            type: OpenIddictConstants.AuthorizationTypes.Permanent,
            scopes: scopes,
            cancellationToken: cancellationToken))
        {
            return authorization;
        }

        return null;
    }

    private async Task<List<object>> FindUserAuthorizationsAsync(
        string userId,
        string? applicationId,
        CancellationToken cancellationToken)
    {
        var authorizations = new List<object>();
        if (string.IsNullOrWhiteSpace(applicationId))
        {
            return authorizations;
        }

        await foreach (var authorization in authorizationManager.FindAsync(
            subject: userId,
            client: applicationId,
            status: OpenIddictConstants.Statuses.Valid,
            type: null,
            scopes: null,
            cancellationToken: cancellationToken))
        {
            authorizations.Add(authorization);
        }

        return authorizations;
    }

    private ForbidResult ForbidAuthorization(string error)
    {
        return Forbid(
            authenticationSchemes: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
            properties: new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = error
            }));
    }
}

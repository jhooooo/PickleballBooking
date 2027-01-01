using Microsoft.Extensions.Hosting;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using PickleballBooking.Web.Data;

namespace PickleballBooking.Web.Features.Mcp;

public sealed class McpOAuthClientSeeder(
    IServiceScopeFactory scopeFactory,
    IHostEnvironment environment) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var applicationManager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        if (!await dbContext.Database.CanConnectAsync(cancellationToken))
        {
            if (environment.IsProduction())
            {
                throw new InvalidOperationException(
                    "The MCP OAuth client cannot be provisioned because the booking database is unavailable.");
            }

            return;
        }

        var appliedMigrations = await dbContext.Database.GetAppliedMigrationsAsync(cancellationToken);
        if (!appliedMigrations.Any(migration =>
            migration.EndsWith("_AddMcpOAuth", StringComparison.Ordinal)))
        {
            if (environment.IsProduction())
            {
                throw new InvalidOperationException(
                    "Apply the AddMcpOAuth database migration before starting the production application.");
            }

            return;
        }

        var descriptor = CreateClientDescriptor();
        var existing = await applicationManager.FindByClientIdAsync(
            McpOAuthConfiguration.ClientId,
            cancellationToken);
        if (existing is null)
        {
            await applicationManager.CreateAsync(descriptor, cancellationToken);
        }
        else
        {
            await applicationManager.UpdateAsync(existing, descriptor, cancellationToken);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private OpenIddictApplicationDescriptor CreateClientDescriptor()
    {
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ApplicationType = OpenIddictConstants.ApplicationTypes.Native,
            ClientId = McpOAuthConfiguration.ClientId,
            ClientType = OpenIddictConstants.ClientTypes.Public,
            ConsentType = OpenIddictConstants.ConsentTypes.Explicit,
            DisplayName = McpOAuthConfiguration.ClientName
        };

        descriptor.RedirectUris.Add(new Uri("http://127.0.0.1:33418/"));
        descriptor.RedirectUris.Add(new Uri("https://vscode.dev/redirect"));
        descriptor.Permissions.Add(OpenIddictConstants.Permissions.Endpoints.Authorization);
        descriptor.Permissions.Add(OpenIddictConstants.Permissions.Endpoints.Token);
        descriptor.Permissions.Add(OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode);
        descriptor.Permissions.Add(OpenIddictConstants.Permissions.GrantTypes.RefreshToken);
        descriptor.Permissions.Add(OpenIddictConstants.Permissions.ResponseTypes.Code);
        descriptor.Permissions.Add(
            OpenIddictConstants.Permissions.Prefixes.Scope + McpOAuthConfiguration.ApiScope);
        descriptor.Permissions.Add(
            OpenIddictConstants.Permissions.Prefixes.Scope + McpOAuthConfiguration.OfflineAccessScope);
        descriptor.Requirements.Add(
            OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange);

        return descriptor;
    }
}

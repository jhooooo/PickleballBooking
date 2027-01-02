using Microsoft.Extensions.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using OpenIddict.Abstractions;
using OpenIddict.EntityFrameworkCore.Models;
using PickleballBooking.Web.Data;

namespace PickleballBooking.Web.Features.Mcp;

public sealed class McpOAuthClientSeeder(
    IServiceScopeFactory scopeFactory,
    IHostEnvironment environment,
    ILogger<McpOAuthClientSeeder> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var applicationManager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var strategy = dbContext.Database.CreateExecutionStrategy();
        try
        {
            await strategy.ExecuteAsync(async _ =>
            {
                dbContext.ChangeTracker.Clear();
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
                // A failed create may have committed even if OpenIddict cached the earlier miss.
                var existing = await dbContext.Set<OpenIddictEntityFrameworkCoreApplication>()
                    .SingleOrDefaultAsync(application => application.ClientId == McpOAuthConfiguration.ClientId,
                        cancellationToken);
                if (existing is null)
                {
                    await applicationManager.CreateAsync(descriptor, cancellationToken);
                }
                else
                {
                    await applicationManager.UpdateAsync(existing, descriptor, cancellationToken);
                }
            }, cancellationToken);
        }
        catch (Exception exception) when (!environment.IsProduction()
            && exception is SqlException or RetryLimitExceededException)
        {
            logger.LogWarning(exception, "The MCP OAuth client could not be provisioned because the booking database is unavailable.");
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

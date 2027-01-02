using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PickleballBooking.Web.Data;

namespace PickleballBooking.Tests;

public sealed class SqlServerTestDatabase : IAsyncLifetime
{
    public const string ConnectionStringEnvironmentVariable = "PICKLEBALLBOOKING_TEST_SQLSERVER";

    private const string DatabasePrefix = "PickleballBooking_IntegrationTests_";
    private readonly string _masterConnectionString;
    private string? _databaseName;

    public SqlServerTestDatabase()
    {
        var connectionString = Environment.GetEnvironmentVariable(ConnectionStringEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"Set {ConnectionStringEnvironmentVariable} to a SQL Server connection string whose database is master.");
        }

        var builder = new SqlConnectionStringBuilder(connectionString);
        if (!string.Equals(builder.InitialCatalog, "master", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"{ConnectionStringEnvironmentVariable} must target the master database. Tests create and drop only their own temporary database.");
        }

        builder.InitialCatalog = "master";
        builder.Pooling = false;
        builder.ConnectTimeout = 5;
        _masterConnectionString = builder.ConnectionString;
    }

    public string ConnectionString { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        await using var masterConnection = await OpenMasterConnectionAsync();

        _databaseName = DatabasePrefix + Guid.NewGuid().ToString("N");
        await using (var command = masterConnection.CreateCommand())
        {
            command.CommandText = $"CREATE DATABASE [{_databaseName}]";
            await command.ExecuteNonQueryAsync();
        }

        try
        {
            var builder = new SqlConnectionStringBuilder(_masterConnectionString)
            {
                InitialCatalog = _databaseName
            };
            ConnectionString = builder.ConnectionString;

            await using var dbContext = CreateDbContext();
            await dbContext.Database.MigrateAsync();
        }
        catch
        {
            await DropDatabaseAsync(masterConnection);
            throw;
        }
    }

    public BookingDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<BookingDbContext>()
            .UseSqlServer(ConnectionString, sql => sql.EnableRetryOnFailure(
                maxRetryCount: 10, maxRetryDelay: TimeSpan.FromSeconds(30), errorNumbersToAdd: null))
            .Options;

        return new BookingDbContext(options);
    }

    public async Task AddUsersAsync(IEnumerable<string> userIds)
    {
        await using var dbContext = CreateDbContext();
        foreach (var userId in userIds)
        {
            dbContext.Users.Add(new IdentityUser
            {
                Id = userId,
                UserName = userId,
                NormalizedUserName = userId.ToUpperInvariant(),
                Email = $"{userId}@integration-tests.invalid",
                NormalizedEmail = $"{userId}@integration-tests.invalid".ToUpperInvariant()
            });
        }

        await dbContext.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (_databaseName is null)
        {
            return;
        }

        await using var masterConnection = await OpenMasterConnectionAsync();
        await DropDatabaseAsync(masterConnection);
    }

    private async Task<SqlConnection> OpenMasterConnectionAsync()
    {
        SqlException? lastException = null;
        for (var attempt = 0; attempt < 30; attempt++)
        {
            var connection = new SqlConnection(_masterConnectionString);
            try
            {
                await connection.OpenAsync();
                return connection;
            }
            catch (SqlException exception)
            {
                await connection.DisposeAsync();
                lastException = exception;
                if (attempt < 29)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1));
                }
            }
        }

        throw new InvalidOperationException(
            $"Could not connect to SQL Server using {ConnectionStringEnvironmentVariable}; integration tests require a reachable SQL Server.",
            lastException);
    }

    private async Task DropDatabaseAsync(SqlConnection masterConnection)
    {
        if (_databaseName is null)
        {
            return;
        }

        await using var command = masterConnection.CreateCommand();
        command.CommandText = $"""
            IF DB_ID(N'{_databaseName}') IS NOT NULL
            BEGIN
                ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [{_databaseName}];
            END
            """;
        await command.ExecuteNonQueryAsync();
        _databaseName = null;
    }
}

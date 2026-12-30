namespace PickleballBooking.BugFixAgent.Tests;

// The SQL Server service container must report healthy before any step runs, so a rejected
// SA password fails the job at startup instead of as a connection error during the tests.
public sealed class SqlServiceHealthCheckTests
{
    [Theory]
    [InlineData("ci.yml")]
    [InlineData("bugfix-agent.yml")]
    public void SqlServerServiceHasAHealthCheckThatLogsInAsSa(string fileName)
    {
        var workflow = ReadWorkflow(fileName).ReplaceLineEndings("\n");

        Assert.Contains("--health-cmd \"/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P $MSSQL_SA_PASSWORD", workflow);
        Assert.Contains("--health-retries 20", workflow);
        Assert.Contains("--health-interval 5s", workflow);
        Assert.Contains("--health-start-period 10s", workflow);
    }

    private static string ReadWorkflow(string fileName)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var path = Path.Combine(directory.FullName, ".github", "workflows", fileName);
            if (File.Exists(path))
            {
                return File.ReadAllText(path);
            }
        }

        throw new FileNotFoundException(fileName + " was not found above the test output folder.");
    }
}

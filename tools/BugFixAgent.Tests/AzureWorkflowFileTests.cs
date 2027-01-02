namespace PickleballBooking.BugFixAgent.Tests;

// Static checks of the Azure deployment workflow: it must run only after CI succeeds on main.
public sealed class AzureWorkflowFileTests
{
    private static readonly string Workflow = ReadWorkflow().ReplaceLineEndings("\n");

    [Fact]
    public void DeploymentStartsOnlyFromACompletedCiRun()
    {
        Assert.Contains("on:\n  workflow_run:\n    workflows: [CI]\n    types: [completed]\n    branches: [main]\n", Workflow);
        Assert.DoesNotContain("push:", Workflow);
        Assert.DoesNotContain("workflow_dispatch", Workflow);
        Assert.DoesNotContain("pull_request", Workflow);
    }

    [Fact]
    public void BuildRunsOnlyForSuccessfulPushRunsOnMainFromThisRepository()
    {
        Assert.Contains("github.event.workflow_run.conclusion == 'success'", Workflow);
        Assert.Contains("github.event.workflow_run.event == 'push'", Workflow);
        Assert.Contains("github.event.workflow_run.head_branch == 'main'", Workflow);
        Assert.Contains("github.event.workflow_run.head_repository.full_name == github.repository", Workflow);
        Assert.Contains("needs: build", Workflow);
    }

    [Fact]
    public void BuildChecksOutTheCommitThatCiTested()
    {
        var (build, _) = SplitJobs();

        Assert.Contains("ref: ${{ github.event.workflow_run.head_sha }}", build);
        Assert.DoesNotContain("github.sha", Workflow);
    }

    [Fact]
    public void MigrationScriptIsUploadedBeforeTheProductionGate()
    {
        var (build, deploy) = SplitJobs();

        Assert.Contains("name: Generate database migration script", build);
        Assert.Contains("dotnet ef migrations script --idempotent --output ./migrate.sql", build);
        Assert.Contains(
            "name: Upload migration script\n        uses: actions/upload-artifact@v4\n        with:\n          name: migration-script\n          path: ./migrate.sql\n          if-no-files-found: error",
            build);
        Assert.Contains("name: Upload published application\n        uses: actions/upload-artifact@v4\n        with:\n          name: published-app\n          path: ./publish/", build);
        Assert.Contains("    needs: build\n    environment: production\n", deploy);
        Assert.DoesNotContain("azure/sql-action", build);
    }

    [Fact]
    public void ApprovedDeployUsesBuildArtifactsAndWakesDatabaseBeforeMigrating()
    {
        var (_, deploy) = SplitJobs();

        Assert.Contains("name: Download published application\n        uses: actions/download-artifact@v4\n        with:\n          name: published-app\n          path: ./publish", deploy);
        Assert.Contains("name: Download migration script\n        uses: actions/download-artifact@v4\n        with:\n          name: migration-script", deploy);
        Assert.DoesNotContain("actions/checkout", deploy);

        var download = deploy.IndexOf("name: Download migration script", StringComparison.Ordinal);
        var wake = deploy.IndexOf("name: Wake the database", StringComparison.Ordinal);
        var wait = deploy.IndexOf("name: Wait for the database to resume", StringComparison.Ordinal);
        var migrate = deploy.IndexOf("name: Apply database migrations", StringComparison.Ordinal);
        var publish = deploy.IndexOf("name: Deploy to Azure Web App", StringComparison.Ordinal);
        Assert.True(download >= 0 && download < wake && wake < wait && wait < migrate && migrate < publish);
        Assert.Contains("uses: azure/sql-action@v2.3\n        continue-on-error: true", deploy[wake..wait]);
        Assert.Contains("path: ./wake.sql", deploy[wake..wait]);
        Assert.Contains("run: sleep 60", deploy[wait..migrate]);
        Assert.Contains("uses: azure/sql-action@v2.3", deploy[migrate..publish]);
        Assert.Contains("path: ./migrate.sql", deploy[migrate..publish]);
        Assert.Contains("package: ./publish", deploy[publish..]);
    }

    private static (string Build, string Deploy) SplitJobs()
    {
        var deploy = Workflow.IndexOf("\n  deploy:\n", StringComparison.Ordinal);
        Assert.True(deploy >= 0, "Deploy job is missing.");
        return (Workflow[..deploy], Workflow[deploy..]);
    }

    private static string ReadWorkflow()
    {
        const string fileName = "main_pickleballbooking-test-web.yml";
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

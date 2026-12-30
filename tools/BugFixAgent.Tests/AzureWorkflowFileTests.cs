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
        Assert.Contains("ref: ${{ github.event.workflow_run.head_sha }}", Workflow);
        Assert.DoesNotContain("github.sha", Workflow);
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

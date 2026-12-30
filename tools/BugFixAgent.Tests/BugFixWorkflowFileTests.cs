namespace PickleballBooking.BugFixAgent.Tests;

// Static checks of .github/workflows/bugfix-agent.yml: the safety rules live in job-level settings.
public sealed class BugFixWorkflowFileTests
{
    private const string OwnerAndLabelGate =
        "github.event.label.name == 'agent-fix' && github.event.sender.login == github.repository_owner";

    private static readonly string Workflow = File.ReadAllText(FindWorkflowPath()).ReplaceLineEndings("\n");

    [Fact]
    public void EveryJobRunsOnlyForTheOwnerAddingTheAgentFixLabel()
    {
        foreach (var job in new[] { "fix", "test", "publish" })
        {
            Assert.Contains(OwnerAndLabelGate, IfLine(job));
        }

        Assert.StartsWith("if: ${{ always() && " + OwnerAndLabelGate, IfLine("publish"));
        Assert.Contains("needs.fix.result == 'success'", IfLine("test"));
        Assert.Contains("types: [labeled]", Workflow);
    }

    [Fact]
    public void FixAndTestJobsHaveReadOnlyAccessAndOnlyFixHasTheGeminiKey()
    {
        foreach (var job in new[] { "fix", "test" })
        {
            var text = Job(job);
            Assert.Contains("permissions:\n      contents: read", text);
            Assert.DoesNotContain("write", text);
            Assert.Contains("persist-credentials: false", text);
        }

        Assert.Contains("GEMINI_API_KEY: ${{ secrets.GEMINI_API_KEY }}", Job("fix"));
        Assert.DoesNotContain("GEMINI", Job("test"));
        Assert.DoesNotContain("GEMINI", Job("publish"));
        Assert.Contains("secrets.BUGFIX_CI_SQL_PASSWORD", Job("test"));
        Assert.DoesNotContain("PICKLEBALLBOOKING_CI_SQL_PASSWORD", Workflow);
    }

    [Fact]
    public void PatchIncludesNewFilesAndPublishRechecksItBeforeApplyingIt()
    {
        var fix = Job("fix");
        Assert.Contains("git add -A", fix);
        Assert.Contains("git diff --cached --binary", fix);

        var publish = Job("publish");
        Assert.Contains("--expected-sha256", publish);
        Assert.True(
            publish.IndexOf("validate-patch", StringComparison.Ordinal)
            < publish.IndexOf("git apply", StringComparison.Ordinal));
        Assert.Contains("contents: write", publish);
        Assert.DoesNotContain("dotnet test", publish);
    }

    private static string Job(string name)
    {
        var start = Workflow.IndexOf($"\n  {name}:\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"Job {name} was not found.");
        var lines = Workflow[(start + 1)..].Split('\n');
        var jobLines = new List<string> { lines[0] };
        foreach (var line in lines.Skip(1))
        {
            if (line.Length > 0 && !line.StartsWith("   ", StringComparison.Ordinal))
            {
                break;
            }

            jobLines.Add(line);
        }

        return string.Join('\n', jobLines);
    }

    private static string IfLine(string job)
    {
        return Job(job).Split('\n')
            .First(line => line.StartsWith("    if:", StringComparison.Ordinal))
            .Trim();
    }

    private static string FindWorkflowPath()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var path = Path.Combine(directory.FullName, ".github", "workflows", "bugfix-agent.yml");
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new FileNotFoundException("bugfix-agent.yml was not found above the test output folder.");
    }
}

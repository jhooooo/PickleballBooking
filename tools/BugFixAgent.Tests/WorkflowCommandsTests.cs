namespace PickleballBooking.BugFixAgent.Tests;

public sealed class WorkflowCommandsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"WorkflowCommandsTests-{Guid.NewGuid():N}");

    public WorkflowCommandsTests()
    {
        Directory.CreateDirectory(_directory);
    }

    [Fact]
    public void SummaryFile_RoundTripsTheAgentSummary()
    {
        var path = Path.Combine(_directory, "nested", "summary.json");

        BugFixSummaryFile.Write(path, new BugFixSummary("cause", "fixed", "None", ["PickleballBooking.Web/A.cs"]));
        var summary = BugFixSummaryFile.Read(path);

        Assert.Equal("cause", summary.Cause);
        Assert.Equal("fixed", summary.Fixed);
        Assert.Equal("None", summary.NotFixed);
        Assert.Equal(["PickleballBooking.Web/A.cs"], summary.ChangedFiles);
    }

    [Fact]
    public void ValidatePatch_WritesAReportFromTheRealPatchAndFailsOnMismatchedHash()
    {
        var patch = WritePatch("PickleballBooking.Tests/Existing.cs", isNew: false);
        var report = Path.Combine(_directory, "report.json");

        var (exitCode, output, _) = Run("validate-patch", patch, "--report", report);
        Assert.Equal(0, exitCode);
        Assert.Contains("Patch OK: 1 file(s)", output);
        var document = BugFixSummaryFile.ReadReport(report);
        Assert.Equal(["PickleballBooking.Tests/Existing.cs"], document.ChangedExistingTests);

        var mismatch = Run("validate-patch", patch, "--expected-sha256", new string('0', 64));
        Assert.Equal(1, mismatch.ExitCode);
        Assert.Contains("hash", mismatch.Error);
    }

    [Fact]
    public void RenderComment_Success_UsesTheRealRunDataAndLimitsUntrustedText()
    {
        var files = WriteRunData(
            new BugFixSummary(
                new string('c', 1_000) + " @everyone",
                new string('f', 1_000),
                new string('n', 1_000),
                ["not-used.cs"]),
            "PickleballBooking.Tests/Existing.cs");

        var comment = RenderToText(
            "comment", "success", files, "--test-result", "passed", "--pr-url", "https://github.com/o/r/pull/7");

        Assert.Contains("**Cause:**", comment);
        Assert.Contains("[at]everyone", comment);
        Assert.DoesNotContain("@", comment);
        Assert.Contains("**Pull request:** https://github.com/o/r/pull/7", comment);
        Assert.Contains("changed existing test files: `PickleballBooking.Tests/Existing.cs`", comment);
        Assert.Contains("result: passed", comment);
        Assert.Contains("- `PickleballBooking.Tests/Existing.cs`", comment);
        Assert.DoesNotContain("not-used.cs", comment);
        var agentText = comment.Split('\n')
            .Where(line => line.StartsWith("**Cause:**") || line.StartsWith("**Fixed:**") || line.StartsWith("**Not fixed:**"))
            .Sum(line => line.Length);
        Assert.True(agentText <= WorkflowCommands.MaximumAgentTextCharacters + "**Not fixed:** ".Length * 3);
    }

    [Fact]
    public void RenderComment_Failure_NamesTheStepAndStatesNoPullRequestWasOpened()
    {
        var output = Path.Combine(_directory, "comment.md");

        var exitCode = WorkflowCommands.Run(
            ["render", "comment", "--outcome", "failure", "--issue", "7", "--failed-step", "Test",
             "--reason", "The proposed patch did not build.", "--run-url", "https://example.test/run/1", "--out", output],
            new StringWriter(),
            new StringWriter());

        Assert.Equal(0, exitCode);
        var comment = File.ReadAllText(output);
        Assert.Contains("The **Test** step failed. The proposed patch did not build. No pull request was opened.", comment);
        Assert.Contains("https://example.test/run/1", comment);
    }

    [Fact]
    public void Sanitize_RemovesMentionsAndKeys()
    {
        var text = WorkflowCommands.Sanitize("ping @someone AIzaSyA1234567890abcdefghijklmnopqrstu ghp_abcdefghijklmnopqrstuvwxyz0123", 500);

        Assert.DoesNotContain("@", text);
        Assert.DoesNotContain("AIza", text);
        Assert.DoesNotContain("ghp_", text);
        Assert.Equal(10, WorkflowCommands.Sanitize("0123456789ABCDEF", 10).Length);
    }

    [Fact]
    public void RenderPullRequest_FlagsChangesToExistingTestsOnly()
    {
        var withChange = WriteRunData(new BugFixSummary("c", "f", "None", []), "PickleballBooking.Tests/Existing.cs");
        var withoutChange = WriteRunData(new BugFixSummary("c", "f", "None", []), null, "PickleballBooking.Tests/NewTests.cs");

        var flaggedBody = RenderToText("pr-body", "success", withChange, "--test-result", "passed");
        var flaggedTitle = RenderToText("pr-title", "success", withChange, "--issue-title", "Wrong @price");
        var plainBody = RenderToText("pr-body", "success", withoutChange, "--test-result", "passed");
        var plainTitle = RenderToText("pr-title", "success", withoutChange, "--issue-title", "Wrong price");

        Assert.Contains("WARNING: this pull request changes existing tests", flaggedBody);
        Assert.Contains("> - `PickleballBooking.Tests/Existing.cs`", flaggedBody);
        Assert.Equal("[Existing tests changed] Fix #7: Wrong [at]price", flaggedTitle);
        Assert.DoesNotContain("WARNING", plainBody);
        Assert.Contains("added test files: `PickleballBooking.Tests/NewTests.cs`", plainBody);
        Assert.Equal("Fix #7: Wrong price", plainTitle);
        Assert.Contains("Approve workflows to run", plainBody);
        Assert.Contains("Refs #7", plainBody);
    }

    [Fact]
    public void Commands_RejectBadArguments()
    {
        Assert.Equal(2, Run("validate-patch").ExitCode);
        Assert.Equal(2, Run("render", "comment", "--outcome", "success", "--issue", "x", "--out", "o").ExitCode);
        Assert.Equal(2, Run("render", "comment", "--bogus", "1").ExitCode);
        Assert.True(WorkflowCommands.IsWorkflowCommand(["render"]));
        Assert.False(WorkflowCommands.IsWorkflowCommand(["issue.txt"]));
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    private string RenderToText(string kind, string outcome, (string Summary, string Report) files, params string[] extra)
    {
        var output = Path.Combine(_directory, $"{kind}-{Guid.NewGuid():N}.txt");
        var args = new List<string>
        {
            "render", kind, "--outcome", outcome, "--issue", "7",
            "--summary", files.Summary, "--report", files.Report, "--out", output
        };
        args.AddRange(extra);

        var errors = new StringWriter();
        Assert.True(WorkflowCommands.Run([.. args], new StringWriter(), errors) == 0, errors.ToString());
        return File.ReadAllText(output);
    }

    private (string Summary, string Report) WriteRunData(
        BugFixSummary summary,
        string? modifiedTest,
        string? addedTest = null)
    {
        var files = new List<PatchFile>();
        if (modifiedTest is not null)
        {
            files.Add(new PatchFile(modifiedTest, IsNew: false));
        }

        if (addedTest is not null)
        {
            files.Add(new PatchFile(addedTest, IsNew: true));
        }

        var summaryPath = Path.Combine(_directory, $"summary-{Guid.NewGuid():N}.json");
        var reportPath = Path.Combine(_directory, $"report-{Guid.NewGuid():N}.json");
        BugFixSummaryFile.Write(summaryPath, summary);
        BugFixSummaryFile.WriteReport(reportPath, new PatchReport(new string('a', 64), files));
        return (summaryPath, reportPath);
    }

    private string WritePatch(string path, bool isNew)
    {
        var header = isNew
            ? $"new file mode 100644\nindex 0000000..1111111\n--- /dev/null\n+++ b/{path}\n"
            : $"index 1111111..2222222 100644\n--- a/{path}\n+++ b/{path}\n";
        var patchPath = Path.Combine(_directory, $"{Guid.NewGuid():N}.patch");
        File.WriteAllText(patchPath, $"diff --git a/{path} b/{path}\n{header}@@ -1 +1 @@\n-a\n+b\n");
        return patchPath;
    }

    private static (int ExitCode, string Output, string Error) Run(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exitCode = WorkflowCommands.Run(args, output, error);
        return (exitCode, output.ToString(), error.ToString());
    }
}

namespace PickleballBooking.BugFixAgent.Tests;

public sealed class CodeQlWorkflowFileTests
{
    private static readonly string Workflow = ReadWorkflow().ReplaceLineEndings("\n");

    [Fact]
    public void ScansPullRequestsMainPushesAndWeekly()
    {
        Assert.Contains("on:\n  push:\n    branches: [main]\n  pull_request:\n  schedule:\n    - cron: '25 2 * * 1'\n", Workflow);
        Assert.DoesNotContain("pull_request_target", Workflow);
    }

    [Fact]
    public void UsesOnlyThePermissionsNeededForScanning()
    {
        Assert.Contains("permissions: {}\n", Workflow);
        Assert.Contains("    permissions:\n      contents: read\n      security-events: write\n", Workflow);
        Assert.Contains("persist-credentials: false", Workflow);
        Assert.DoesNotContain("secrets.", Workflow);
    }

    [Fact]
    public void AnalyzesBothLanguagesAndBuildsCSharpBetweenInitAndAnalyze()
    {
        Assert.Contains("- language: csharp\n            build-mode: manual", Workflow);
        Assert.Contains("- language: javascript-typescript\n            build-mode: none", Workflow);
        Assert.Contains("languages: ${{ matrix.language }}\n          build-mode: ${{ matrix.build-mode }}", Workflow);
        Assert.Contains("category: /language:${{ matrix.language }}", Workflow);

        var init = Workflow.IndexOf("uses: github/codeql-action/init@v4", StringComparison.Ordinal);
        var build = Workflow.IndexOf("dotnet build PickleballBooking.slnx", StringComparison.Ordinal);
        var analyze = Workflow.IndexOf("uses: github/codeql-action/analyze@v4", StringComparison.Ordinal);
        Assert.True(init >= 0 && init < build && build < analyze);
        Assert.Contains("name: Build C# for analysis\n        if: matrix.language == 'csharp'", Workflow);
    }

    private static string ReadWorkflow()
    {
        const string fileName = "codeql.yml";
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

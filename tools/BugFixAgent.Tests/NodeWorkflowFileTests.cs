namespace PickleballBooking.BugFixAgent.Tests;

// Every workflow that builds the app must install the one Node version pinned in ClientApp/.nvmrc
// and build the front end before any .NET step that reads wwwroot.
public sealed class NodeWorkflowFileTests
{
    public static TheoryData<string> BuildingWorkflows => new()
    {
        "ci.yml",
        "bugfix-agent.yml",
        "main_pickleballbooking-test-web.yml",
        "codeql.yml",
    };

    [Theory]
    [MemberData(nameof(BuildingWorkflows))]
    public void NodeVersionComesFromTheNvmrcFileOnly(string fileName)
    {
        var workflow = Read(fileName);

        Assert.Contains("node-version-file: PickleballBooking.Web/ClientApp/.nvmrc", workflow);
        Assert.DoesNotContain("node-version:", workflow);
        Assert.Contains("cache-dependency-path: PickleballBooking.Web/ClientApp/package-lock.json", workflow);
    }

    [Theory]
    [MemberData(nameof(BuildingWorkflows))]
    public void FrontEndIsBuiltBeforeTheDotNetBuild(string fileName)
    {
        var workflow = Read(fileName);

        var install = workflow.IndexOf("run: npm ci", StringComparison.Ordinal);
        var build = workflow.IndexOf("run: npm run build", StringComparison.Ordinal);
        var dotnet = workflow.IndexOf("dotnet build PickleballBooking.slnx", StringComparison.Ordinal);
        if (dotnet < 0)
        {
            dotnet = workflow.IndexOf("dotnet publish", StringComparison.Ordinal);
        }

        Assert.True(install >= 0, "npm ci is missing.");
        Assert.True(build > install, "npm run build must follow npm ci.");
        Assert.True(dotnet > build, "The front end must be built before the .NET build or publish.");
    }

    [Theory]
    [InlineData("ci.yml")]
    [InlineData("bugfix-agent.yml")]
    public void TestWorkflowsRunFrontEndChecks(string fileName)
    {
        var workflow = Read(fileName);

        Assert.Contains("run: npm run lint", workflow);
        Assert.Contains("run: npm run typecheck", workflow);
        Assert.Contains("run: npm test", workflow);
    }

    [Fact]
    public void AzureWorkflowChecksTheFrontEndIsInThePublishOutput()
    {
        var workflow = Read("main_pickleballbooking-test-web.yml");

        var publish = workflow.IndexOf("dotnet publish", StringComparison.Ordinal);
        var verify = workflow.IndexOf("test -f ./publish/wwwroot/app/manifest.json", StringComparison.Ordinal);
        var upload = workflow.IndexOf("actions/upload-artifact", StringComparison.Ordinal);

        Assert.True(verify > publish && upload > verify);
        Assert.Contains("./publish/wwwroot/app/assets/*.js", workflow);
    }

    [Fact]
    public void NvmrcPinsOneExactVersion()
    {
        var pin = Read(Path.Combine("..", "PickleballBooking.Web", "ClientApp", ".nvmrc"), workflowFolder: false).Trim();

        Assert.Matches(@"^\d+\.\d+\.\d+$", pin);
    }

    private static string Read(string fileName, bool workflowFolder = true)
    {
        var relative = workflowFolder ? Path.Combine(".github", "workflows", fileName) : Path.Combine(".github", fileName);
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var path = Path.GetFullPath(Path.Combine(directory.FullName, relative));
            if (File.Exists(path))
            {
                return File.ReadAllText(path).ReplaceLineEndings("\n");
            }
        }

        throw new FileNotFoundException(fileName + " was not found above the test output folder.");
    }
}

using System.Diagnostics;
using System.Reflection;
using PickleballBooking.BugFixAgent;

namespace PickleballBooking.BugFixAgent.Tests;

public sealed class RepositoryFileToolsTests : IDisposable
{
    private readonly string _repositoryRoot = Path.Combine(
        Path.GetTempPath(),
        $"BugFixAgentTests-{Guid.NewGuid():N}");
    private readonly string _outsideRoot;
    private readonly RepositoryFileTools _tools;
    private readonly List<string> _junctionPaths = [];

    public RepositoryFileToolsTests()
    {
        Directory.CreateDirectory(Path.Combine(_repositoryRoot, "PickleballBooking.Web"));
        Directory.CreateDirectory(Path.Combine(_repositoryRoot, "PickleballBooking.Tests"));
        _outsideRoot = _repositoryRoot + "-outside";
        Directory.CreateDirectory(_outsideRoot);
        _tools = new RepositoryFileTools(_repositoryRoot);
    }

    [Theory]
    [InlineData(".git/config")]
    [InlineData("PickleballBooking.Web/appsettings.Development.json")]
    [InlineData("PickleballBooking.Web/.env.local")]
    [InlineData("PickleballBooking.Web/service.secrets.json")]
    [InlineData("PickleballBooking.Web/web.config")]
    [InlineData("PickleballBooking.Web/bin/app.dll")]
    [InlineData("PickleballBooking.Web/obj/project.assets.json")]
    public void ListReadAndSearch_RefuseProtectedPaths(string relativePath)
    {
        CreateFile(relativePath, "restricted marker");

        Assert.DoesNotContain(relativePath, _tools.ListFiles(), StringComparer.OrdinalIgnoreCase);
        Assert.Throws<UnauthorizedAccessException>(() => _tools.ReadFile(relativePath));
        Assert.DoesNotContain(
            relativePath,
            _tools.SearchFiles("restricted marker"),
            StringComparer.OrdinalIgnoreCase);
        Assert.Throws<UnauthorizedAccessException>(() => _tools.ListFiles(relativePath));
        Assert.Throws<UnauthorizedAccessException>(
            () => _tools.SearchFiles("restricted marker", relativePath));
    }

    [Fact]
    public void ListFiles_SearchFilesAndReadFile_AllowOrdinaryRepositoryFiles()
    {
        CreateFile("PickleballBooking.Web/BookingService.cs", "court availability");

        Assert.Contains("PickleballBooking.Web/BookingService.cs", _tools.ListFiles());
        Assert.Equal("court availability", _tools.ReadFile("pickleballbooking.web/bookingservice.CS"));
        Assert.Equal(
            ["PickleballBooking.Web/BookingService.cs"],
            _tools.SearchFiles("AVAILABILITY"));
    }

    [Fact]
    public void ListFiles_TreatsDotAsTheRepositoryRoot()
    {
        CreateFile("PickleballBooking.Web/BookingService.cs", "court availability");

        Assert.Equal(_tools.ListFiles(), _tools.ListFiles("."));
    }

    [Fact]
    public void ReadAndWrite_ResolveSymlinksAndJunctionsBeforeApplyingPathRestrictions()
    {
        CreateFile(Path.Combine(_outsideRoot, "outside.cs"), "outside");
        var linkPath = Path.Combine(_repositoryRoot, "PickleballBooking.Web", "linked");
        Directory.CreateSymbolicLink(linkPath, _outsideRoot);

        Assert.Throws<UnauthorizedAccessException>(
            () => _tools.ReadFile("PickleballBooking.Web/linked/outside.cs"));
        Assert.Throws<UnauthorizedAccessException>(
            () => _tools.WriteFile("PickleballBooking.Web/linked/new.cs", "blocked"));
        Assert.DoesNotContain(_tools.ListFiles(), path => path.Contains("outside.cs", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(_tools.SearchFiles("outside"));

        if (OperatingSystem.IsWindows())
        {
            var junctionPath = Path.Combine(_repositoryRoot, "PickleballBooking.Web", "junction");
            CreateJunction(junctionPath, _outsideRoot);
            _junctionPaths.Add(junctionPath);

            Assert.Throws<UnauthorizedAccessException>(
                () => _tools.ReadFile("PickleballBooking.Web/junction/outside.cs"));
            Assert.Throws<UnauthorizedAccessException>(
                () => _tools.WriteFile("PickleballBooking.Web/junction/new.cs", "blocked"));
        }
    }

    [Fact]
    public void WriteFile_ResolvesInRepositorySymlinkBeforeCheckingWritableRoots()
    {
        Directory.CreateDirectory(Path.Combine(_repositoryRoot, ".github"));
        var linkPath = Path.Combine(_repositoryRoot, "PickleballBooking.Web", "github-link");
        Directory.CreateSymbolicLink(linkPath, Path.Combine(_repositoryRoot, ".github"));

        Assert.Throws<UnauthorizedAccessException>(
            () => _tools.WriteFile("PickleballBooking.Web/github-link/workflow.yml", "blocked"));
    }

    [Fact]
    public void WriteFile_RejectsTraversalAndSiblingPrefixPaths()
    {
        Directory.CreateDirectory(Path.Combine(_repositoryRoot, "PickleballBooking.Web-old"));

        Assert.Throws<UnauthorizedAccessException>(
            () => _tools.WriteFile("PickleballBooking.Web/../PickleballBooking.Tests/escape.cs", "blocked"));
        Assert.Throws<UnauthorizedAccessException>(
            () => _tools.WriteFile("PickleballBooking.Web-old/escape.cs", "blocked"));
        Assert.Throws<UnauthorizedAccessException>(
            () => _tools.WriteFile(Path.Combine(_repositoryRoot, "PickleballBooking.Web", "absolute.cs"), "blocked"));
    }

    [Theory]
    [InlineData("PickleballBooking.Web/Directory.Build.rsp")]
    [InlineData("PickleballBooking.Web/App.csproj.user")]
    public void WriteFile_RejectsUnsupportedFileExtensions(string relativePath)
    {
        Assert.Throws<UnauthorizedAccessException>(() => _tools.WriteFile(relativePath, "blocked"));
    }

    [Theory]
    [InlineData("PickleballBooking.Web/ClientApp/src/App.tsx")]
    [InlineData("PickleballBooking.Web/ClientApp/src/main.ts")]
    [InlineData("PickleballBooking.Web/ClientApp/src/components/Grid.css")]
    [InlineData("PickleballBooking.Web/ClientApp/src/legacy.js")]
    public void WriteFile_AllowsFrontEndSourceUnderClientAppSrc(string relativePath)
    {
        _tools.WriteFile(relativePath, "export {};");

        Assert.Contains(relativePath, _tools.GetChangedFiles());
    }

    [Theory]
    [InlineData("PickleballBooking.Web/ClientApp/eslint.config.js")]
    [InlineData("PickleballBooking.Web/ClientApp/vite.config.ts")]
    [InlineData("PickleballBooking.Web/ClientApp/package.json")]
    [InlineData("PickleballBooking.Web/ClientApp/package-lock.json")]
    [InlineData("PickleballBooking.Web/ClientApp/tsconfig.json")]
    [InlineData("PickleballBooking.Web/ClientApp/.nvmrc")]
    [InlineData("PickleballBooking.Web/ClientApp/setup.js")]
    [InlineData("PickleballBooking.Web/ClientApp/src/data.json")]
    [InlineData("PickleballBooking.Web/ClientApp/src/Page.cs")]
    [InlineData("PickleballBooking.Web/ClientApp/src/Page.cshtml")]
    [InlineData("PickleballBooking.Web/ClientApp/srcx/App.tsx")]
    public void WriteFile_RefusesEverythingInClientAppOutsideSrcSourceFiles(string relativePath)
    {
        Assert.Throws<UnauthorizedAccessException>(() => _tools.WriteFile(relativePath, "blocked"));
    }

    [Theory]
    [InlineData("PickleballBooking.Web/ClientApp/node_modules/pkg/index.js")]
    [InlineData("PickleballBooking.Web/ClientApp/src/node_modules/pkg/index.js")]
    [InlineData("PickleballBooking.Web/ClientApp/node_modules/pkg/package.json")]
    public void NodeModules_IsBlockedForListReadSearchAndWrite(string relativePath)
    {
        CreateFile(relativePath, "restricted marker");

        Assert.DoesNotContain(relativePath, _tools.ListFiles(), StringComparer.OrdinalIgnoreCase);
        Assert.Throws<UnauthorizedAccessException>(() => _tools.ReadFile(relativePath));
        Assert.DoesNotContain(relativePath, _tools.SearchFiles("restricted marker"), StringComparer.OrdinalIgnoreCase);
        Assert.Throws<UnauthorizedAccessException>(() => _tools.ListFiles("PickleballBooking.Web/ClientApp/node_modules"));
        Assert.Throws<UnauthorizedAccessException>(() => _tools.SearchFiles("restricted marker", "PickleballBooking.Web/ClientApp/node_modules"));
        Assert.Throws<UnauthorizedAccessException>(() => _tools.WriteFile(relativePath, "blocked"));
    }

    [Fact]
    public void WriteFile_RefusesExistingFilesLargerThanTheReadLimit()
    {
        var originalContent = new string('a', 40_001);
        CreateFile("PickleballBooking.Web/Large.cs", originalContent);

        Assert.ThrowsAny<UnauthorizedAccessException>(
            () => _tools.WriteFile("PickleballBooking.Web/Large.cs", "replacement"));

        Assert.Equal(
            originalContent,
            File.ReadAllText(Path.Combine(_repositoryRoot, "PickleballBooking.Web", "Large.cs")));
        Assert.Empty(_tools.GetChangedFiles());
    }

    [Fact]
    public void WriteFile_AllowsReplacingAnExistingFileAtTheReadLimit()
    {
        CreateFile("PickleballBooking.Web/Limit.cs", new string('a', 40_000));
        var replacement = new string('b', 40_000);

        _tools.WriteFile("PickleballBooking.Web/Limit.cs", replacement);

        Assert.Equal(
            replacement,
            File.ReadAllText(Path.Combine(_repositoryRoot, "PickleballBooking.Web", "Limit.cs")));
        Assert.Equal(["PickleballBooking.Web/Limit.cs"], _tools.GetChangedFiles());
    }

    [Theory]
    [InlineData(".github/workflows/ci.yml")]
    [InlineData("tools/agent.cs")]
    [InlineData("PickleballBooking.Web/agent.csproj")]
    [InlineData("PickleballBooking.Tests/Directory.Build.props")]
    [InlineData("PickleballBooking.Web/Data/Migrations/Initial.cs")]
    [InlineData("requirements.md")]
    [InlineData("agent-requirements.md")]
    [InlineData("PickleballBooking.Web/appsettings.json")]
    public void WriteFile_RejectsProtectedFilesAndDirectories(string relativePath)
    {
        Assert.Throws<UnauthorizedAccessException>(() => _tools.WriteFile(relativePath, "blocked"));
    }

    [Theory]
    [InlineData("PickleballBooking.Web/SHORT~1/Readable.cs")]
    [InlineData("PickleballBooking.Web/Read~1.cs")]
    public void ReadFileAndWriteFile_RejectPathsWithTildeSegments(string relativePath)
    {
        CreateFile(relativePath, "restricted marker");

        Assert.Throws<UnauthorizedAccessException>(() => _tools.ReadFile(relativePath));
        Assert.Throws<UnauthorizedAccessException>(() => _tools.WriteFile(relativePath, "blocked"));
    }

    [Fact]
    public void WriteFile_AllowsAtMostEightDifferentChangedFiles()
    {
        for (var index = 0; index < 8; index++)
        {
            _tools.WriteFile($"PickleballBooking.Web/File{index}.cs", "first version");
        }

        _tools.WriteFile("PickleballBooking.Web/File0.cs", "second version");

        Assert.Throws<UnauthorizedAccessException>(
            () => _tools.WriteFile("PickleballBooking.Tests/File9.cs", "ninth file"));
    }

    [Fact]
    public void PublicTools_DoNotExposeDeleteOrRenameOperations()
    {
        var methodNames = typeof(RepositoryFileTools)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Select(method => method.Name);

        Assert.DoesNotContain(methodNames, name => name.Contains("Delete", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(methodNames, name => name.Contains("Rename", StringComparison.OrdinalIgnoreCase));
    }

    private void CreateFile(string relativePath, string content)
    {
        var path = Path.IsPathRooted(relativePath)
            ? relativePath
            : Path.Combine(_repositoryRoot, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static void CreateJunction(string linkPath, string targetPath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
            Arguments = $"/c mklink /J \"{linkPath}\" \"{targetPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start the junction test helper.");
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("Could not create a temporary directory junction.");
        }
    }

    public void Dispose()
    {
        foreach (var junctionPath in _junctionPaths)
        {
            if (Directory.Exists(junctionPath))
            {
                Directory.Delete(junctionPath, recursive: false);
            }
        }

        if (Directory.Exists(_repositoryRoot))
        {
            Directory.Delete(_repositoryRoot, recursive: true);
        }

        if (Directory.Exists(_outsideRoot))
        {
            Directory.Delete(_outsideRoot, recursive: true);
        }
    }
}

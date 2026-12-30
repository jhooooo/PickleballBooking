using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace PickleballBooking.BugFixAgent.Tests;

public sealed class PatchValidatorTests : IDisposable
{
    private const string ModifiedTest = "PickleballBooking.Tests/BookingTests.cs";
    private const string NewTest = "PickleballBooking.Tests/NewRegressionTests.cs";
    private const string ModifiedSource = "PickleballBooking.Web/Features/Bookings/BookingService.cs";

    private readonly string _repositoryRoot = Path.Combine(Path.GetTempPath(), $"PatchValidatorTests-{Guid.NewGuid():N}");

    [Fact]
    public void Validate_AcceptsNewAndModifiedFilesAndReportsTests()
    {
        var patch = NewFile(NewTest) + Modified(ModifiedSource) + Modified(ModifiedTest);

        var report = PatchValidator.Validate(Bytes(patch));

        Assert.Equal([NewTest, ModifiedSource, ModifiedTest], report.Files.Select(file => file.Path));
        Assert.Equal([NewTest], report.AddedTests);
        Assert.Equal([ModifiedTest], report.ChangedExistingTests);
    }

    [Fact]
    public void Validate_RejectsAHashThatDoesNotMatchTheFixJob()
    {
        var bytes = Bytes(Modified(ModifiedSource));
        var hash = Convert.ToHexString(SHA256.HashData(bytes));

        Assert.Equal(hash.ToLowerInvariant(), PatchValidator.Validate(bytes, hash).Sha256);
        var exception = Assert.Throws<PatchRejectedException>(
            () => PatchValidator.Validate(Bytes(Modified(ModifiedSource) + Modified(ModifiedTest)), hash));
        Assert.Contains("hash", exception.Message);
    }

    [Fact]
    public void Validate_RejectsDeletesRenamesAndBinaryContent()
    {
        AssertRejected(
            $"diff --git a/{ModifiedTest} b/{ModifiedTest}\ndeleted file mode 100644\nindex 1111111..0000000\n--- a/{ModifiedTest}\n+++ /dev/null\n@@ -1 +0,0 @@\n-x\n",
            "deletes");
        AssertRejected(
            $"diff --git a/{ModifiedTest} b/PickleballBooking.Tests/Renamed.cs\nsimilarity index 100%\nrename from {ModifiedTest}\nrename to PickleballBooking.Tests/Renamed.cs\n",
            "rename");
        AssertRejected(
            $"diff --git a/{ModifiedTest} b/{ModifiedTest}\nsimilarity index 90%\nrename from {ModifiedTest}\nrename to {ModifiedTest}\n",
            "renames");
        AssertRejected(
            $"diff --git a/{NewTest} b/{NewTest}\nnew file mode 100644\nindex 0000000..1111111\nGIT binary patch\nliteral 3\nIcmZQz0000100\n\n",
            "binary");
    }

    [Theory]
    [InlineData(".github/workflows/bugfix-agent.cs")]
    [InlineData("tools/BugFixAgent/Program.cs")]
    [InlineData("PickleballBooking.Web/PickleballBooking.Web.csproj")]
    [InlineData("PickleballBooking.Web/appsettings.json")]
    [InlineData("PickleballBooking.Web/Migrations/20260101_Init.cs")]
    [InlineData("PickleballBooking.Web/Properties/launchSettings.cs")]
    [InlineData("requirements.md")]
    [InlineData("PickleballBooking.Web/../tools/Evil.cs")]
    [InlineData("PickleballBooking.Web/bin/Debug/Generated.cs")]
    [InlineData("PickleballBooking.WebExtra/Other.cs")]
    [InlineData("PickleballBooking.Web/Notes.txt")]
    public void Validate_RejectsPathsOutsideTheAllowedFiles(string path)
    {
        AssertRejected(NewFile(path), "not allowed");
    }

    [Theory]
    [InlineData("PickleballBooking.Web/ClientApp/eslint.config.js")]
    [InlineData("PickleballBooking.Web/ClientApp/vite.config.ts")]
    [InlineData("PickleballBooking.Web/ClientApp/package.json")]
    [InlineData("PickleballBooking.Web/ClientApp/package-lock.json")]
    [InlineData("PickleballBooking.Web/ClientApp/src/data.json")]
    [InlineData("PickleballBooking.Web/ClientApp/src/Page.cs")]
    [InlineData("PickleballBooking.Web/ClientApp/node_modules/pkg/index.js")]
    [InlineData("PickleballBooking.Web/ClientApp/src/node_modules/pkg/index.js")]
    public void Validate_RejectsClientAppFilesOutsideSrcAndNodeModules(string path)
    {
        AssertRejected(NewFile(path), "not allowed");
    }

    [Theory]
    [InlineData("PickleballBooking.Web/ClientApp/src/App.tsx")]
    [InlineData("PickleballBooking.Web/ClientApp/src/App.test.tsx")]
    [InlineData("PickleballBooking.Web/ClientApp/src/api/client.ts")]
    [InlineData("PickleballBooking.Web/ClientApp/src/styles.css")]
    [InlineData("PickleballBooking.Web/ClientApp/src/legacy.js")]
    public void Validate_AcceptsClientAppSourceFilesUnderSrc(string path)
    {
        Assert.Single(PatchValidator.Validate(Bytes(NewFile(path))).Files);
    }

    [Fact]
    public void Validate_RejectsMoreThanEightFiles()
    {
        var nineFiles = string.Concat(Enumerable.Range(1, 9).Select(number => NewFile($"PickleballBooking.Web/File{number}.cs")));
        var eightFiles = string.Concat(Enumerable.Range(1, 8).Select(number => NewFile($"PickleballBooking.Web/File{number}.cs")));

        Assert.Equal(8, PatchValidator.Validate(Bytes(eightFiles)).Files.Count);
        AssertRejected(nineFiles, "limit is 8");
    }

    [Fact]
    public void Validate_RejectsEmptyPatchesModesAndDuplicates()
    {
        AssertRejected(string.Empty, "empty");
        AssertRejected(NewFile(NewTest).Replace("100644", "100755"), "mode");
        AssertRejected(NewFile(NewTest).Replace("100644", "120000"), "mode");
        AssertRejected(Modified(ModifiedSource).Replace(" 100644", " 100755"), "mode");
        AssertRejected(Modified(ModifiedSource) + Modified(ModifiedSource), "twice");
        AssertRejected("not a patch\n", "git file header");
    }

    [Fact]
    public void Validate_AcceptsPatchesCreatedByGitIncludingNewUntrackedFiles()
    {
        InitializeRepository();
        WriteFile(ModifiedTest, "class A { }\n");
        RunGit("add -A");
        RunGit("commit -q -m base");

        WriteFile(ModifiedTest, "class A { int x; }\n");
        WriteFile(NewTest, "class B { }\r\nclass C { }\r\n");
        RunGit("add -A");
        var patchBytes = Encoding.UTF8.GetBytes(RunGit("diff --cached --binary"));

        Assert.DoesNotContain(NewTest, RunGit("diff --binary"));
        var report = PatchValidator.Validate(patchBytes);

        Assert.Equal([ModifiedTest, NewTest], report.Files.Select(file => file.Path).Order());
        Assert.Equal([NewTest], report.AddedTests);
        Assert.Equal([ModifiedTest], report.ChangedExistingTests);

        RunGit("reset -q --hard");
        File.Delete(Path.Combine(_repositoryRoot, ModifiedTest));
        RunGit("add -A");
        Assert.Throws<PatchRejectedException>(
            () => PatchValidator.Validate(Encoding.UTF8.GetBytes(RunGit("diff --cached --binary"))));
    }

    public void Dispose()
    {
        if (Directory.Exists(_repositoryRoot))
        {
            foreach (var file in Directory.EnumerateFiles(_repositoryRoot, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(_repositoryRoot, recursive: true);
        }
    }

    private static void AssertRejected(string patch, string expectedMessage)
    {
        var exception = Assert.Throws<PatchRejectedException>(() => PatchValidator.Validate(Bytes(patch)));
        Assert.Contains(expectedMessage, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] Bytes(string patch) => Encoding.UTF8.GetBytes(patch);

    private static string NewFile(string path) =>
        $"diff --git a/{path} b/{path}\nnew file mode 100644\nindex 0000000..1111111\n--- /dev/null\n+++ b/{path}\n@@ -0,0 +1 @@\n        +class X {{ }}\n";

    private static string Modified(string path) =>
                $"diff --git a/{path} b/{path}\nindex 1111111..2222222 100644\n--- a/{path}\n+++ b/{path}\n@@ -1 +1 @@\n-class X {{ }}\n+class X {{ int y; }}\n";

    private void InitializeRepository()
    {
        Directory.CreateDirectory(_repositoryRoot);
        RunGit("init -q");
        RunGit("config user.email test@example.com");
        RunGit("config user.name Test");
        RunGit("config core.autocrlf false");
    }

    private void WriteFile(string relativePath, string content)
    {
        var path = Path.Combine(_repositoryRoot, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private string RunGit(string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("git", arguments)
        {
            WorkingDirectory = _repositoryRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        })!;
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"git {arguments} failed: {error}");
        return output;
    }
}

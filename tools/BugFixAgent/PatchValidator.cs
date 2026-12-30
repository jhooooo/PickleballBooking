using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PickleballBooking.BugFixAgent;

public sealed record PatchFile(string Path, bool IsNew);

public sealed record PatchReport(string Sha256, IReadOnlyList<PatchFile> Files)
{
    private const string TestsFolderPrefix = "PickleballBooking.Tests/";

    public IReadOnlyList<string> AddedTests => Files
        .Where(file => file.IsNew && file.Path.StartsWith(TestsFolderPrefix, StringComparison.Ordinal))
        .Select(file => file.Path)
        .ToArray();

    public IReadOnlyList<string> ChangedExistingTests => Files
        .Where(file => !file.IsNew && file.Path.StartsWith(TestsFolderPrefix, StringComparison.Ordinal))
        .Select(file => file.Path)
        .ToArray();
}

public sealed class PatchRejectedException(string message) : Exception(message);

public static partial class PatchValidator
{
    [GeneratedRegex(@"^diff --git a/([A-Za-z0-9._/-]+) b/([A-Za-z0-9._/-]+)$")]
    private static partial Regex DiffHeaderPattern();

    [GeneratedRegex(@"^index [0-9a-f]+\.\.[0-9a-f]+ (\d{6})$")]
    private static partial Regex ModifiedIndexPattern();

    [GeneratedRegex(@"^index [0-9a-f]+\.\.[0-9a-f]+$")]
    private static partial Regex NewFileIndexPattern();

    // Validates the output of `git diff --cached --binary`; throws PatchRejectedException on any violation.
    public static PatchReport Validate(byte[] patchBytes, string? expectedSha256 = null)
    {
        ArgumentNullException.ThrowIfNull(patchBytes);

        var sha256 = Convert.ToHexString(SHA256.HashData(patchBytes)).ToLowerInvariant();
        if (expectedSha256 is not null
            && !string.Equals(expectedSha256.Trim(), sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new PatchRejectedException("The patch hash does not match the hash recorded by the Fix job.");
        }

        if (patchBytes.Length == 0)
        {
            throw new PatchRejectedException("The patch is empty; the agent made no changes.");
        }

        var files = new List<PatchFile>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? currentPath = null;
        var currentIsNew = false;
        var inHunk = false;
        var sawModeLine = false;

        void FinishFile()
        {
            if (currentPath is not null)
            {
                files.Add(new PatchFile(currentPath, currentIsNew));
            }
        }

        foreach (var rawLine in Encoding.UTF8.GetString(patchBytes).Split('\n'))
        {
            var line = rawLine.EndsWith('\r') && !inHunk ? rawLine[..^1] : rawLine;
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                FinishFile();
                var match = DiffHeaderPattern().Match(line);
                if (!match.Success || match.Groups[1].Value != match.Groups[2].Value)
                {
                    throw new PatchRejectedException("The patch contains a rename, copy or unsupported path header.");
                }

                currentPath = match.Groups[1].Value;
                if (!RepositoryFileTools.IsAllowedPatchPath(currentPath))
                {
                    throw new PatchRejectedException($"The patch changes a path that is not allowed: {currentPath}");
                }

                if (!seenPaths.Add(currentPath))
                {
                    throw new PatchRejectedException($"The patch lists the same file twice: {currentPath}");
                }

                currentIsNew = false;
                inHunk = false;
                sawModeLine = false;
                continue;
            }

            if (currentPath is null)
            {
                if (line.Length == 0)
                {
                    continue;
                }

                throw new PatchRejectedException("The patch does not start with a git file header.");
            }

            if (inHunk)
            {
                if (line.Length == 0 || line[0] is ' ' or '+' or '-' or '\\' or '\r' || line.StartsWith("@@ ", StringComparison.Ordinal))
                {
                    continue;
                }

                throw new PatchRejectedException($"The patch has unexpected content for {currentPath}.");
            }

            if (line.Length == 0)
            {
                continue;
            }

            if (line == "new file mode 100644")
            {
                currentIsNew = true;
                sawModeLine = true;
            }
            else if (line.StartsWith("@@ ", StringComparison.Ordinal))
            {
                inHunk = true;
            }
            else if (line.StartsWith("index ", StringComparison.Ordinal))
            {
                var modifiedMatch = ModifiedIndexPattern().Match(line);
                var validNew = currentIsNew && NewFileIndexPattern().IsMatch(line);
                var validModified = !currentIsNew && modifiedMatch.Success && modifiedMatch.Groups[1].Value == "100644";
                if (!validNew && !validModified)
                {
                    throw new PatchRejectedException($"The patch changes the file mode of {currentPath}.");
                }
            }
            else if (line == "--- /dev/null")
            {
                if (!currentIsNew)
                {
                    throw new PatchRejectedException($"The patch deletes or recreates {currentPath}.");
                }
            }
            else if (line == $"--- a/{currentPath}" || line == $"+++ b/{currentPath}")
            {
                if (currentIsNew && line.StartsWith("--- a/", StringComparison.Ordinal))
                {
                    throw new PatchRejectedException($"The patch header for {currentPath} is inconsistent.");
                }
            }
            else
            {
                throw new PatchRejectedException(DescribeUnsupportedHeader(line, currentPath, sawModeLine));
            }
        }

        FinishFile();
        if (files.Count == 0)
        {
            throw new PatchRejectedException("The patch changes no files.");
        }

        if (files.Count > RepositoryFileTools.MaximumChangedFiles)
        {
            throw new PatchRejectedException(
                $"The patch changes {files.Count} files; the limit is {RepositoryFileTools.MaximumChangedFiles}.");
        }

        return new PatchReport(sha256, files);
    }

    private static string DescribeUnsupportedHeader(string line, string path, bool sawModeLine)
    {
        if (line.StartsWith("deleted file mode", StringComparison.Ordinal))
        {
            return $"The patch deletes {path}.";
        }

        if (line.StartsWith("rename ", StringComparison.Ordinal)
            || line.StartsWith("similarity index", StringComparison.Ordinal)
            || line.StartsWith("dissimilarity index", StringComparison.Ordinal)
            || line.StartsWith("copy ", StringComparison.Ordinal))
        {
            return $"The patch renames or copies {path}.";
        }

        if (line.StartsWith("GIT binary patch", StringComparison.Ordinal)
            || line.StartsWith("Binary files", StringComparison.Ordinal))
        {
            return $"The patch contains binary content for {path}.";
        }

        return sawModeLine || line.Contains("mode", StringComparison.Ordinal)
            ? $"The patch uses an unsupported file mode for {path}."
            : $"The patch has an unsupported header line for {path}.";
    }
}

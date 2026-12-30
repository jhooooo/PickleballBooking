using System.Text;

namespace PickleballBooking.BugFixAgent;

public sealed class RepositoryFileTools
{
    public const int MaximumReadableFileCharacters = 40_000;

    public const int MaximumChangedFiles = 8;
    private static readonly string[] WritableDirectories =
    [
        "PickleballBooking.Web",
        "PickleballBooking.Tests"
    ];

    private readonly string _repositoryRoot;
    private readonly string[] _writableDirectories;
    private readonly HashSet<string> _changedFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _writeLock = new();

    public RepositoryFileTools(string repositoryRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        var fullRepositoryRoot = Path.GetFullPath(repositoryRoot);
        if (!Directory.Exists(fullRepositoryRoot))
        {
            throw new DirectoryNotFoundException($"Repository root does not exist: {repositoryRoot}");
        }

        _repositoryRoot = ResolvePhysicalPath(fullRepositoryRoot)
            ?? throw new UnauthorizedAccessException("Could not resolve the repository root.");
        _writableDirectories = WritableDirectories
            .Select(directory => ResolvePhysicalPath(Path.Combine(_repositoryRoot, directory))
                ?? Path.Combine(_repositoryRoot, directory))
            .ToArray();
    }

    public IReadOnlyList<string> ListFiles(string? relativeDirectory = null)
    {
        var startDirectory = relativeDirectory is null or "."
            ? _repositoryRoot
            : ResolveForRead(relativeDirectory);
        if (!Directory.Exists(startDirectory))
        {
            throw new DirectoryNotFoundException($"Directory does not exist: {relativeDirectory}");
        }

        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visitedDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var directories = new Stack<string>();
        directories.Push(startDirectory);

        while (directories.TryPop(out var directory))
        {
            var resolvedDirectory = ResolvePhysicalPath(directory);
            if (resolvedDirectory is null
                || !IsWithin(_repositoryRoot, resolvedDirectory)
                || IsReadProtected(resolvedDirectory)
                || !visitedDirectories.Add(resolvedDirectory))
            {
                continue;
            }

            foreach (var entry in Directory.EnumerateFileSystemEntries(resolvedDirectory))
            {
                var resolvedEntry = ResolvePhysicalPath(entry);
                if (resolvedEntry is null
                    || !IsWithin(_repositoryRoot, resolvedEntry)
                    || IsReadProtected(resolvedEntry))
                {
                    continue;
                }

                if (Directory.Exists(resolvedEntry))
                {
                    directories.Push(resolvedEntry);
                }
                else if (File.Exists(resolvedEntry))
                {
                    files.Add(ToRepositoryPath(resolvedEntry));
                }
            }
        }

        return files.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public string ReadFile(string relativePath)
    {
        var path = ResolveForRead(relativePath);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"File does not exist: {relativePath}", relativePath);
        }

        return File.ReadAllText(path);
    }

    public IReadOnlyList<string> SearchFiles(string query, string? relativeDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);

        return ListFiles(relativeDirectory)
            .Where(path => ReadFile(path).Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    public void WriteFile(string relativePath, string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var path = ResolveForRead(relativePath);
        if (!_writableDirectories.Any(directory => IsStrictlyWithin(directory, path))
            || !IsWritableFile(ToRepositoryPath(path).Split('/'))
            || IsWriteProtected(path))
        {
            throw new UnauthorizedAccessException($"Writes are not allowed for path: {relativePath}");
        }

        if (Directory.Exists(path))
        {
            throw new UnauthorizedAccessException($"Writes must target a file: {relativePath}");
        }

        lock (_writeLock)
        {
            var existingContent = ReadExistingContent(path);

            if (string.Equals(existingContent, content, StringComparison.Ordinal))
            {
                return;
            }

            if (!_changedFiles.Contains(path) && _changedFiles.Count >= MaximumChangedFiles)
            {
                throw new UnauthorizedAccessException(
                    $"A run may change at most {MaximumChangedFiles} different files.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            _changedFiles.Add(path);
        }
    }

    private static string? ReadExistingContent(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        using var reader = new StreamReader(path);
        var buffer = new char[MaximumReadableFileCharacters + 1];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = reader.Read(buffer, length, buffer.Length - length);
            if (read == 0)
            {
                break;
            }

            length += read;
        }

        if (length > MaximumReadableFileCharacters)
        {
            throw new ExistingFileTooLargeException(MaximumReadableFileCharacters);
        }

        return new string(buffer, 0, length);
    }

    public IReadOnlyList<string> GetChangedFiles()
    {
        lock (_writeLock)
        {
            return _changedFiles
                .Select(ToRepositoryPath)
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    private string ResolveForRead(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var normalizedPath = relativePath.Replace('\\', Path.DirectorySeparatorChar)
            .Replace('/', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(normalizedPath)
            || normalizedPath.Contains(':')
            || normalizedPath.Split(Path.DirectorySeparatorChar)
                .Any(segment => segment is "." or ".." || segment.Contains('~')))
        {
            throw new UnauthorizedAccessException("Only normalized repository-relative paths are allowed.");
        }

        var fullPath = Path.GetFullPath(Path.Combine(_repositoryRoot, normalizedPath));
        var resolvedPath = ResolvePhysicalPath(fullPath);
        if (resolvedPath is null
            || !IsWithin(_repositoryRoot, resolvedPath)
            || IsReadProtected(resolvedPath))
        {
            throw new UnauthorizedAccessException($"Access is not allowed for path: {relativePath}");
        }

        return resolvedPath;
    }

    private bool IsReadProtected(string fullPath)
    {
        if (!IsWithin(_repositoryRoot, fullPath))
        {
            return true;
        }

        var relativePath = Path.GetRelativePath(_repositoryRoot, fullPath);
        return relativePath.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar])
            .Any(IsReadProtectedSegment);
    }

    private static bool IsReadProtectedSegment(string segment)
    {
        if (segment.Equals(".git", StringComparison.OrdinalIgnoreCase)
            || segment.Equals("bin", StringComparison.OrdinalIgnoreCase)
            || segment.Equals("obj", StringComparison.OrdinalIgnoreCase)
            || segment.Equals("node_modules", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var name = segment;
        return name.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase)
            || name.Contains("settings", StringComparison.OrdinalIgnoreCase)
            || name.Contains("secret", StringComparison.OrdinalIgnoreCase)
            || name.Equals(".env", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith(".env.", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".env", StringComparison.OrdinalIgnoreCase)
            || name.Equals("credentials", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("credentials.", StringComparison.OrdinalIgnoreCase)
            || name.Equals("config", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("config.", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".config", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".key", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".pem", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".pfx", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".p12", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsWriteProtected(string fullPath)
    {
        var relativePath = Path.GetRelativePath(_repositoryRoot, fullPath);
        return relativePath.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar])
            .Any(IsWriteProtectedSegment);
    }

    private static bool IsWriteProtectedSegment(string segment)
    {
        return segment.Equals(".github", StringComparison.OrdinalIgnoreCase)
            || segment.Equals("tools", StringComparison.OrdinalIgnoreCase)
            || segment.Equals("migrations", StringComparison.OrdinalIgnoreCase)
            || IsReadProtectedSegment(segment)
            || IsProjectOrRequirementsFile(segment);
    }

    // Applies the agent's write policy to a git-style, forward-slash repository path.
    public static bool IsAllowedPatchPath(string repositoryPath)
    {
        if (string.IsNullOrEmpty(repositoryPath)
            || repositoryPath.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-' or '/')))
        {
            return false;
        }

        var segments = repositoryPath.Split('/');
        return segments.Length >= 2
            && WritableDirectories.Contains(segments[0], StringComparer.Ordinal)
            && segments.All(segment => segment.Length > 0 && segment is not ("." or "..") && !segment.Contains('~'))
            && !segments.Any(IsWriteProtectedSegment)
            && IsWritableFile(segments);
    }

    private static bool IsProjectOrRequirementsFile(string name)
    {
        var extension = Path.GetExtension(name);
        return extension.Equals(".csproj", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".fsproj", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".vbproj", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".sln", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".slnx", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".props", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".targets", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".proj", StringComparison.OrdinalIgnoreCase)
            || name.Equals("global.json", StringComparison.OrdinalIgnoreCase)
            || name.Equals("nuget.config", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("requirements", StringComparison.OrdinalIgnoreCase);
    }

    // Inside ClientApp only src/** is writable, and only with front end source extensions.
    private static bool IsWritableFile(string[] segments)
    {
        var extension = Path.GetExtension(segments[^1]);
        if (segments.Length >= 3
            && segments[0].Equals("PickleballBooking.Web", StringComparison.OrdinalIgnoreCase)
            && segments[1].Equals("ClientApp", StringComparison.OrdinalIgnoreCase))
        {
            return segments.Length >= 4
                && segments[2].Equals("src", StringComparison.OrdinalIgnoreCase)
                && (extension.Equals(".ts", StringComparison.OrdinalIgnoreCase)
                    || extension.Equals(".tsx", StringComparison.OrdinalIgnoreCase)
                    || extension.Equals(".css", StringComparison.OrdinalIgnoreCase)
                    || extension.Equals(".js", StringComparison.OrdinalIgnoreCase));
        }

        return extension.Equals(".cs", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".cshtml", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".css", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".js", StringComparison.OrdinalIgnoreCase);
    }

    private string ToRepositoryPath(string fullPath)
    {
        return Path.GetRelativePath(_repositoryRoot, fullPath)
            .Replace(Path.DirectorySeparatorChar, '/');
    }

    private static string? ResolvePhysicalPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var pathRoot = Path.GetPathRoot(fullPath)
            ?? throw new UnauthorizedAccessException($"Path has no root: {path}");
        var currentPath = pathRoot;

        foreach (var segment in fullPath[pathRoot.Length..]
                     .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                         StringSplitOptions.RemoveEmptyEntries))
        {
            var candidatePath = FindExistingName(currentPath, segment)
                ?? Path.Combine(currentPath, segment);
            var isDirectory = Directory.Exists(candidatePath);
            var exists = isDirectory || File.Exists(candidatePath);
            var fileSystemInfo = isDirectory
                ? (FileSystemInfo)new DirectoryInfo(candidatePath)
                : new FileInfo(candidatePath);

            if (exists && (fileSystemInfo.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                var target = fileSystemInfo.ResolveLinkTarget(returnFinalTarget: true);
                if (target is null)
                {
                    return null;
                }

                currentPath = Path.GetFullPath(target.FullName);
            }
            else if (!exists)
            {
                var directoryLinkTarget = new DirectoryInfo(candidatePath).LinkTarget;
                var isDirectoryLink = directoryLinkTarget is not null;
                var linkInfo = isDirectoryLink
                    ? (FileSystemInfo)new DirectoryInfo(candidatePath)
                    : new FileInfo(candidatePath);
                var linkTarget = isDirectoryLink ? directoryLinkTarget : linkInfo.LinkTarget;
                if (linkTarget is null)
                {
                    currentPath = candidatePath;
                    continue;
                }

                var target = linkInfo.ResolveLinkTarget(returnFinalTarget: true);
                if (target is null)
                {
                    return null;
                }

                currentPath = Path.GetFullPath(target.FullName);
            }
            else
            {
                currentPath = candidatePath;
            }
        }

        return Path.GetFullPath(currentPath);
    }

    private static string? FindExistingName(string parentPath, string segment)
    {
        if (!Directory.Exists(parentPath))
        {
            return null;
        }

        var matches = Directory.EnumerateFileSystemEntries(parentPath)
            .Where(entry => string.Equals(
                Path.GetFileName(entry),
                segment,
                StringComparison.OrdinalIgnoreCase))
            .Take(2)
            .ToArray();
        if (matches.Length > 1)
        {
            throw new UnauthorizedAccessException($"Path segment is ambiguous: {segment}");
        }

        return matches.SingleOrDefault();
    }

    private static bool IsWithin(string parentPath, string path)
    {
        return string.Equals(parentPath, path, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(
                EnsureTrailingSeparator(parentPath),
                StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsStrictlyWithin(string parentPath, string path)
    {
        return !string.Equals(parentPath, path, StringComparison.OrdinalIgnoreCase)
            && path.StartsWith(
                EnsureTrailingSeparator(parentPath),
                StringComparison.OrdinalIgnoreCase);
    }

    private static string EnsureTrailingSeparator(string path)
    {
        return Path.EndsInDirectorySeparator(path)
            ? path
            : path + Path.DirectorySeparatorChar;
    }
}

internal sealed class ExistingFileTooLargeException(int maximumCharacters)
    : UnauthorizedAccessException(
        $"Existing files larger than {maximumCharacters} characters cannot be overwritten.");

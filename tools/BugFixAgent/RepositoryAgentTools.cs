using Microsoft.Extensions.AI;

namespace PickleballBooking.BugFixAgent;

public sealed class RepositoryAgentTools
{
    private const int MaximumSearchCharacters = 6_000;
    private const int MaximumListCharacters = 6_000;
    private const int MaximumSearchQueryCharacters = 256;

    private readonly RepositoryFileTools _fileTools;
    private readonly TextWriter _toolCallOutput;
    private readonly object _outputLock = new();

    public RepositoryAgentTools(RepositoryFileTools fileTools, TextWriter toolCallOutput)
    {
        ArgumentNullException.ThrowIfNull(fileTools);
        ArgumentNullException.ThrowIfNull(toolCallOutput);

        _fileTools = fileTools;
        _toolCallOutput = toolCallOutput;
    }

    public IReadOnlyList<AITool> CreateTools()
    {
        return
        [
            AIFunctionFactory.Create(
                (Func<string?, CancellationToken, Task<string>>)ListFiles,
                "ListFiles",
                "List repository files or files below a repository-relative directory."),
            AIFunctionFactory.Create(
                (Func<string?, CancellationToken, Task<string>>)ReadFile,
                "ReadFile",
                "Read one repository-relative file."),
            AIFunctionFactory.Create(
                (Func<string?, string?, CancellationToken, Task<string>>)SearchFiles,
                "SearchFiles",
                "Search repository file contents and return matching paths."),
            AIFunctionFactory.Create(
                (Func<string?, string?, CancellationToken, Task<string>>)WriteFile,
                "WriteFile",
                "Write one repository-relative file subject to the repository file tools' restrictions.")
        ];
    }

    public string ReadRepositoryDocument(string relativePath)
    {
        LogToolCall("ReadFile", relativePath);
        return _fileTools.ReadFile(relativePath);
    }

    private Task<string> ListFiles(string? relativeDirectory, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LogToolCall("ListFiles", relativeDirectory);
        try
        {
            return Task.FromResult(Clip(
                string.Join(Environment.NewLine, _fileTools.ListFiles(relativeDirectory)),
                MaximumListCharacters));
        }
        catch (UnauthorizedAccessException)
        {
            return Task.FromResult("Error: path blocked.");
        }
        catch (ArgumentException)
        {
            return Task.FromResult("Error: invalid tool input.");
        }
        catch (DirectoryNotFoundException)
        {
            return Task.FromResult("Error: directory not found.");
        }
        catch (IOException)
        {
            return Task.FromResult("Error: directory could not be read.");
        }
    }

    private Task<string> ReadFile(string? relativePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LogToolCall("ReadFile", relativePath ?? "<missing path>");
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return Task.FromResult("Error: invalid tool input.");
        }

        try
        {
            return Task.FromResult(Clip(
                _fileTools.ReadFile(relativePath),
                RepositoryFileTools.MaximumReadableFileCharacters));
        }
        catch (UnauthorizedAccessException)
        {
            return Task.FromResult("Error: path blocked.");
        }
        catch (ArgumentException)
        {
            return Task.FromResult("Error: invalid tool input.");
        }
        catch (FileNotFoundException)
        {
            return Task.FromResult("Error: file not found.");
        }
        catch (DirectoryNotFoundException)
        {
            return Task.FromResult("Error: directory not found.");
        }
        catch (IOException)
        {
            return Task.FromResult("Error: file could not be read.");
        }
    }

    private Task<string> SearchFiles(
        string? query,
        string? relativeDirectory,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LogToolCall("SearchFiles", relativeDirectory);
        if (string.IsNullOrWhiteSpace(query) || query.Length > MaximumSearchQueryCharacters)
        {
            return Task.FromResult("Error: search query must be between 1 and 256 characters.");
        }

        try
        {
            return Task.FromResult(Clip(
                string.Join(Environment.NewLine, _fileTools.SearchFiles(query, relativeDirectory)),
                MaximumSearchCharacters));
        }
        catch (UnauthorizedAccessException)
        {
            return Task.FromResult("Error: path blocked.");
        }
        catch (ArgumentException)
        {
            return Task.FromResult("Error: invalid tool input.");
        }
        catch (DirectoryNotFoundException)
        {
            return Task.FromResult("Error: directory not found.");
        }
        catch (IOException)
        {
            return Task.FromResult("Error: search could not read repository files.");
        }
    }

    private Task<string> WriteFile(
        string? relativePath,
        string? content,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LogToolCall("WriteFile", relativePath ?? "<missing path>");
        if (string.IsNullOrWhiteSpace(relativePath) || content is null)
        {
            return Task.FromResult("Error: invalid tool input.");
        }

        try
        {
            _fileTools.WriteFile(relativePath, content);
            return Task.FromResult("File written.");
        }
        catch (ExistingFileTooLargeException)
        {
            return Task.FromResult(
                $"Error: the existing file exceeds the {RepositoryFileTools.MaximumReadableFileCharacters}-character limit and was not overwritten.");
        }
        catch (UnauthorizedAccessException)
        {
            return Task.FromResult("Error: path blocked.");
        }
        catch (ArgumentException)
        {
            return Task.FromResult("Error: invalid tool input.");
        }
        catch (DirectoryNotFoundException)
        {
            return Task.FromResult("Error: directory not found.");
        }
        catch (IOException)
        {
            return Task.FromResult("Error: file could not be written.");
        }
    }

    private void LogToolCall(string toolName, string? path)
    {
        var safePath = string.IsNullOrWhiteSpace(path)
            ? "<repository root>"
            : path.Replace('\r', ' ').Replace('\n', ' ');
        if (safePath.Length > 240)
        {
            safePath = safePath[..240] + "...";
        }

        lock (_outputLock)
        {
            _toolCallOutput.WriteLine($"Tool call: {toolName} path={safePath}");
        }
    }

    private static string Clip(string content, int maximumCharacters)
    {
        if (content.Length <= maximumCharacters)
        {
            return content;
        }

        const string truncationMarker = "[Output truncated.]";
        return content[..(maximumCharacters - truncationMarker.Length)] + truncationMarker;
    }
}

using Google.GenAI;
using Microsoft.Extensions.AI;
using PickleballBooking.BugFixAgent;

return await BugFixAgentProgram.RunAsync(args);

internal static class BugFixAgentProgram
{
    private const string DefaultGeminiModel = "gemini-3.1-flash-lite";
    private const string GeminiApiKeyVariable = "GEMINI_API_KEY";

    public static async Task<int> RunAsync(string[] args)
    {
        if (WorkflowCommands.IsWorkflowCommand(args))
        {
            return WorkflowCommands.Run(args, Console.Out, Console.Error);
        }

        string? summaryFile = null;
        if (args.Length == 3 && args[1] == "--summary-file")
        {
            summaryFile = args[2];
            args = [args[0]];
        }

        if (args.Length != 1)
        {
            Console.Error.WriteLine("Usage: dotnet run --project .\\tools\\BugFixAgent -- <issue-text-file> [--summary-file <json-file>]");
            return 2;
        }

        var apiKey = Environment.GetEnvironmentVariable(GeminiApiKeyVariable);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            Console.Error.WriteLine($"Set the {GeminiApiKeyVariable} environment variable before running the agent.");
            return 2;
        }

        IssueTextFile issue;
        try
        {
            issue = IssueTextFile.Parse(await File.ReadAllTextAsync(args[0]));
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
        catch (IOException)
        {
            Console.Error.WriteLine("The issue text file could not be read.");
            return 2;
        }
        catch (UnauthorizedAccessException)
        {
            Console.Error.WriteLine("The issue text file could not be read.");
            return 2;
        }

        var repositoryRoot = Directory.GetCurrentDirectory();
        RepositoryFileTools fileTools;
        try
        {
            fileTools = new RepositoryFileTools(repositoryRoot);
        }
        catch (ArgumentException)
        {
            Console.Error.WriteLine("Run the agent from the repository root.");
            return 2;
        }
        catch (DirectoryNotFoundException)
        {
            Console.Error.WriteLine("Run the agent from the repository root.");
            return 2;
        }
        catch (UnauthorizedAccessException)
        {
            Console.Error.WriteLine("The repository root could not be accessed.");
            return 2;
        }

        var repositoryAgentTools = new RepositoryAgentTools(fileTools, Console.Out);
        string requirements;
        string repositoryInstructions;
        try
        {
            requirements = repositoryAgentTools.ReadRepositoryDocument("requirements.md");
            repositoryInstructions = repositoryAgentTools.ReadRepositoryDocument(".github/copilot-instructions.md");
        }
        catch (UnauthorizedAccessException)
        {
            Console.Error.WriteLine("The required repository instructions could not be read.");
            return 1;
        }
        catch (IOException)
        {
            Console.Error.WriteLine("The required repository instructions could not be read.");
            return 1;
        }

        var model = Environment.GetEnvironmentVariable("GEMINI_MODEL");
        if (string.IsNullOrWhiteSpace(model))
        {
            model = DefaultGeminiModel;
        }

        using var geminiClient = GeminiClientFactory.CreateClient(apiKey);
        var chatClient = geminiClient.AsIChatClient(model);
        var agent = new LocalBugFixAgent(chatClient, fileTools, repositoryAgentTools);

        using var cancellationSource = new CancellationTokenSource();
        ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellationSource.Cancel();
        };
        Console.CancelKeyPress += cancelHandler;

        try
        {
            var summary = await BugFixAgentOutput.RunAndPrintAsync(
                () => agent.RunAsync(
                    issue.Title,
                    issue.Body,
                    requirements,
                    repositoryInstructions,
                    cancellationSource.Token),
                fileTools,
                Console.Out);
            if (summaryFile is not null)
            {
                BugFixSummaryFile.Write(summaryFile, summary);
            }

            return 0;
        }
        catch (ModelRequestLimitExceededException)
        {
            Console.Error.WriteLine("Stopped: the 20-request model limit was reached.");
            return 1;
        }
        catch (GeminiRateLimitException exception)
        {
            Console.Error.WriteLine(GeminiRequestErrorFormatter.Format(
                exception.StatusCode,
                exception.ErrorMessage,
                apiKey));
            Console.Error.WriteLine("The run stopped without retrying.");
            return 1;
        }
        catch (ModelRequestTimeoutException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        catch (AgentRunTimeoutException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        catch (OperationCanceledException) when (cancellationSource.IsCancellationRequested)
        {
            Console.Error.WriteLine("The agent run was cancelled.");
            return 1;
        }
        catch (ApiException exception)
        {
            Console.Error.WriteLine(GeminiRequestErrorFormatter.Format(
                exception.StatusCode,
                exception.Message,
                apiKey));
            return 1;
        }
        catch (HttpRequestException exception)
        {
            Console.Error.WriteLine(GeminiRequestErrorFormatter.Format(
                exception.StatusCode is { } statusCode ? (int)statusCode : null,
                exception.Message,
                apiKey));
            return 1;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("The summary file could not be written.");
            return 1;
        }
        catch (InvalidOperationException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }
    }

}

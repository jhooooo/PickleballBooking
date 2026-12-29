using System.ClientModel;
using System.ClientModel.Primitives;
using Microsoft.Extensions.AI;
using OpenAI;
using PickleballBooking.BugFixAgent;

return await BugFixAgentProgram.RunAsync(args);

internal static class BugFixAgentProgram
{
    private const string GeminiEndpoint = "https://generativelanguage.googleapis.com/v1beta/openai/";
    private const string DefaultGeminiModel = "gemini-3.1-flash-lite";
    private const string GeminiApiKeyVariable = "GEMINI_API_KEY";

    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine("Usage: dotnet run --project .\\tools\\BugFixAgent -- <issue-text-file>");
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

        var openAiClient = new OpenAIClient(
            new ApiKeyCredential(apiKey),
            new OpenAIClientOptions
            {
                Endpoint = new Uri(GeminiEndpoint),
                RetryPolicy = new ClientRetryPolicy(maxRetries: 0)
            });
        var chatClient = openAiClient.GetChatClient(model).AsIChatClient();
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
            var summary = await agent.RunAsync(
                issue.Title,
                issue.Body,
                requirements,
                repositoryInstructions,
                cancellationSource.Token);
            PrintSummary(summary);
            return 0;
        }
        catch (ModelRequestLimitExceededException)
        {
            Console.Error.WriteLine("Stopped: the 20-request model limit was reached.");
            return 1;
        }
        catch (GeminiRateLimitException)
        {
            Console.Error.WriteLine("Gemini rate limit reached. The run stopped without retrying.");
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
        catch (ClientResultException)
        {
            Console.Error.WriteLine("The Gemini request failed.");
            return 1;
        }
        catch (HttpRequestException)
        {
            Console.Error.WriteLine("Gemini could not be reached.");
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

    private static void PrintSummary(BugFixSummary summary)
    {
        Console.WriteLine($"Cause: {summary.Cause}");
        Console.WriteLine($"Fixed: {summary.Fixed}");
        Console.WriteLine($"Not fixed: {summary.NotFixed}");
        Console.WriteLine("Changed files:");
        if (summary.ChangedFiles.Count == 0)
        {
            Console.WriteLine("- None");
            return;
        }

        foreach (var path in summary.ChangedFiles)
        {
            Console.WriteLine($"- {path}");
        }
    }
}

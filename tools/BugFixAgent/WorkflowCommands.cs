using System.Text;
using System.Text.RegularExpressions;

namespace PickleballBooking.BugFixAgent;

public static partial class WorkflowCommands
{
    public const int MaximumAgentTextCharacters = 2_000;
    private const int MaximumReasonCharacters = 300;
    private const int MaximumTitleCharacters = 120;

    [GeneratedRegex(@"AIza[0-9A-Za-z_\-]{20,}|gh[pousr]_[0-9A-Za-z]{20,}|github_pat_[0-9A-Za-z_]{20,}")]
    private static partial Regex SecretPattern();

    public static bool IsWorkflowCommand(string[] args)
    {
        return args.Length > 0 && args[0] is "validate-patch" or "render";
    }

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        try
        {
            return args[0] == "validate-patch"
                ? ValidatePatch(args[1..], output)
                : Render(args[1..], output);
        }
        catch (PatchRejectedException exception)
        {
            error.WriteLine($"Patch rejected: {exception.Message}");
            return 1;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException
            or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            error.WriteLine(exception.Message);
            return 2;
        }
    }

    private static int ValidatePatch(string[] args, TextWriter output)
    {
        var (positional, options) = ParseOptions(args, ["expected-sha256", "report"]);
        if (positional.Count != 1)
        {
            throw new ArgumentException("Usage: validate-patch <patch-file> [--expected-sha256 <hex>] [--report <file>]");
        }

        var report = PatchValidator.Validate(
            File.ReadAllBytes(positional[0]),
            options.GetValueOrDefault("expected-sha256"));
        if (options.TryGetValue("report", out var reportPath))
        {
            BugFixSummaryFile.WriteReport(reportPath, report);
        }

        output.WriteLine($"Patch OK: {report.Files.Count} file(s), sha256 {report.Sha256}.");
        return 0;
    }

    private static int Render(string[] args, TextWriter output)
    {
        var (positional, options) = ParseOptions(
            args,
            ["outcome", "issue", "issue-title", "summary", "report", "test-result", "failed-step", "reason", "pr-url", "run-url", "out"]);
        if (positional.Count != 1 || !options.ContainsKey("out"))
        {
            throw new ArgumentException("Usage: render <comment|pr-body|pr-title> --out <file> [options]");
        }

        var issue = int.TryParse(options.GetValueOrDefault("issue"), out var issueNumber) && issueNumber > 0
            ? issueNumber
            : throw new ArgumentException("--issue must be a positive issue number.");
        var succeeded = options.GetValueOrDefault("outcome") switch
        {
            "success" => true,
            "failure" => false,
            _ => throw new ArgumentException("--outcome must be success or failure.")
        };

        var text = positional[0] switch
        {
            "comment" => succeeded ? RenderSuccessComment(issue, options) : RenderFailureComment(issue, options),
            "pr-body" => RenderPullRequestBody(issue, options),
            "pr-title" => RenderPullRequestTitle(issue, options),
            _ => throw new ArgumentException("The render kind must be comment, pr-body or pr-title.")
        };

        File.WriteAllText(options["out"], text, new UTF8Encoding(false));
        output.WriteLine($"Wrote {positional[0]}.");
        return 0;
    }

    private static string RenderSuccessComment(int issue, Dictionary<string, string> options)
    {
        var (summary, report) = ReadRunData(options);
        var builder = new StringBuilder();
        builder.AppendLine($"### Bug-fix agent result for #{issue}").AppendLine();
        AppendAgentFields(builder, summary);
        builder.AppendLine($"**Tests:** {DescribeTests(report, options)}").AppendLine();
        builder.AppendLine($"**Not fixed:** {summary.NotFixed}").AppendLine();
        builder.AppendLine($"**Pull request:** {Sanitize(Require(options, "pr-url"), 200)}").AppendLine();
        builder.AppendLine("**Changed files:**");
        foreach (var file in report.Files)
        {
            builder.AppendLine($"- `{file}`");
        }

        return builder.ToString();
    }

    private static string RenderFailureComment(int issue, Dictionary<string, string> options)
    {
        var step = Sanitize(Require(options, "failed-step"), 60);
        var reason = Sanitize(Require(options, "reason"), MaximumReasonCharacters).ReplaceLineEndings(" ");
        var builder = new StringBuilder();
        builder.AppendLine($"### Bug-fix agent result for #{issue}").AppendLine();
        builder.AppendLine($"The **{step}** step failed. {reason} No pull request was opened.");
        if (options.TryGetValue("run-url", out var runUrl))
        {
            builder.AppendLine().AppendLine($"Workflow run: {Sanitize(runUrl, 200)}");
        }

        return builder.ToString();
    }

    private static string RenderPullRequestBody(int issue, Dictionary<string, string> options)
    {
        var (summary, report) = ReadRunData(options);
        var builder = new StringBuilder();
        builder.AppendLine($"Refs #{issue}").AppendLine();
        AppendAgentFields(builder, summary);
        builder.AppendLine($"**Tests:** {DescribeTests(report, options)}").AppendLine();
        builder.AppendLine($"**Not fixed:** {summary.NotFixed}").AppendLine();
        if (report.ChangedExistingTests.Count > 0)
        {
            builder.AppendLine("> **WARNING: this pull request changes existing tests.** The agent must never delete, skip or weaken a test. Review every change to these files:");
            foreach (var test in report.ChangedExistingTests)
            {
                builder.AppendLine($"> - `{test}`");
            }

            builder.AppendLine();
        }

        builder.AppendLine("**Changed files:**");
        foreach (var file in report.Files)
        {
            builder.AppendLine($"- `{file}`");
        }

        builder.AppendLine().AppendLine(
            "**Checks:** this pull request was opened by a workflow using `GITHUB_TOKEN`, so GitHub holds the " +
            "`build-and-test` run until a person with write access selects **Approve workflows to run** in the merge box.");
        return builder.ToString();
    }

    private static string RenderPullRequestTitle(int issue, Dictionary<string, string> options)
    {
        var report = BugFixSummaryFile.ReadReport(Require(options, "report"));
        var title = Sanitize(Require(options, "issue-title"), MaximumTitleCharacters).ReplaceLineEndings(" ").Trim();
        var prefix = report.ChangedExistingTests.Count > 0 ? "[Existing tests changed] " : string.Empty;
        return $"{prefix}Fix #{issue}: {title}";
    }

    private static (BugFixSummaryDocument Summary, PatchReportDocument Report) ReadRunData(Dictionary<string, string> options)
    {
        var summary = BugFixSummaryFile.Read(Require(options, "summary"));
        var report = BugFixSummaryFile.ReadReport(Require(options, "report"));
        var budget = MaximumAgentTextCharacters;
        string Take(string value)
        {
            var cleaned = Sanitize(value, Math.Max(budget, 0));
            budget -= cleaned.Length;
            return cleaned;
        }

        return (
            new BugFixSummaryDocument(Take(summary.Cause), Take(summary.Fixed), Take(summary.NotFixed), report.Files),
            report);
    }

    private static void AppendAgentFields(StringBuilder builder, BugFixSummaryDocument summary)
    {
        builder.AppendLine($"**Cause:** {summary.Cause}").AppendLine();
        builder.AppendLine($"**Fixed:** {summary.Fixed}").AppendLine();
    }

    private static string DescribeTests(PatchReportDocument report, Dictionary<string, string> options)
    {
        var result = options.GetValueOrDefault("test-result") is "passed" ? "passed" : "not passed";
        var added = report.AddedTests.Count > 0 ? string.Join(", ", report.AddedTests.Select(test => $"`{test}`")) : "none";
        var changed = report.ChangedExistingTests.Count > 0
            ? string.Join(", ", report.ChangedExistingTests.Select(test => $"`{test}`"))
            : "none";
        return $"added test files: {added}; changed existing test files: {changed}; result: {result}.";
    }

    // Agent text is untrusted: no mentions, no keys, bounded length.
    public static string Sanitize(string value, int maximumCharacters)
    {
        var cleaned = value.Replace("@", "[at]", StringComparison.Ordinal);
        var apiKey = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
        if (!string.IsNullOrWhiteSpace(apiKey) && apiKey.Length >= 8)
        {
            cleaned = cleaned.Replace(apiKey, "[redacted]", StringComparison.Ordinal);
        }

        cleaned = SecretPattern().Replace(cleaned, "[redacted]");
        return cleaned.Length <= maximumCharacters ? cleaned : cleaned[..maximumCharacters];
    }

    private static string Require(Dictionary<string, string> options, string name)
    {
        return options.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new ArgumentException($"--{name} is required.");
    }

    private static (List<string> Positional, Dictionary<string, string> Options) ParseOptions(
        string[] args,
        string[] allowedOptions)
    {
        var positional = new List<string>();
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < args.Length; index++)
        {
            if (!args[index].StartsWith("--", StringComparison.Ordinal))
            {
                positional.Add(args[index]);
                continue;
            }

            var name = args[index][2..];
            if (!allowedOptions.Contains(name) || index + 1 >= args.Length)
            {
                throw new ArgumentException($"Unknown or incomplete option: {args[index]}");
            }

            options[name] = args[++index];
        }

        return (positional, options);
    }
}

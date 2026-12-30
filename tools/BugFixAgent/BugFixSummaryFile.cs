using System.Text.Json;

namespace PickleballBooking.BugFixAgent;

public sealed record BugFixSummaryDocument(
    string Cause,
    string Fixed,
    string NotFixed,
    IReadOnlyList<string> ChangedFiles);

public static class BugFixSummaryFile
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public static void Write(string path, BugFixSummary summary)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(summary);

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var document = new BugFixSummaryDocument(summary.Cause, summary.Fixed, summary.NotFixed, summary.ChangedFiles);
        File.WriteAllText(path, JsonSerializer.Serialize(document, JsonOptions));
    }

    public static BugFixSummaryDocument Read(string path)
    {
        return JsonSerializer.Deserialize<BugFixSummaryDocument>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidOperationException("The summary file is empty.");
    }

    public static void WriteReport(string path, PatchReport report)
    {
        var document = new PatchReportDocument(
            report.Sha256,
            report.Files.Select(file => file.Path).ToArray(),
            report.AddedTests,
            report.ChangedExistingTests);
        File.WriteAllText(path, JsonSerializer.Serialize(document, JsonOptions));
    }

    public static PatchReportDocument ReadReport(string path)
    {
        return JsonSerializer.Deserialize<PatchReportDocument>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidOperationException("The patch report is empty.");
    }
}

public sealed record PatchReportDocument(
    string Sha256,
    IReadOnlyList<string> Files,
    IReadOnlyList<string> AddedTests,
    IReadOnlyList<string> ChangedExistingTests);

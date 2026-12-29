namespace PickleballBooking.BugFixAgent;

public static class BugFixAgentOutput
{
    public static async Task<BugFixSummary> RunAndPrintAsync(
        Func<Task<BugFixSummary>> run,
        RepositoryFileTools fileTools,
        TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(fileTools);
        ArgumentNullException.ThrowIfNull(output);

        try
        {
            var summary = await run();
            output.WriteLine($"Cause: {summary.Cause}");
            output.WriteLine($"Fixed: {summary.Fixed}");
            output.WriteLine($"Not fixed: {summary.NotFixed}");
            return summary;
        }
        finally
        {
            PrintChangedFiles(fileTools.GetChangedFiles(), output);
        }
    }

    private static void PrintChangedFiles(IReadOnlyList<string> changedFiles, TextWriter output)
    {
        output.WriteLine("Changed files:");
        if (changedFiles.Count == 0)
        {
            output.WriteLine("- None");
            return;
        }

        foreach (var path in changedFiles)
        {
            output.WriteLine($"- {path}");
        }
    }
}

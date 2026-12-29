namespace PickleballBooking.BugFixAgent;

public sealed record IssueTextFile(string Title, string Body)
{
    public const int MaximumCharacters = 30_000;

    public static IssueTextFile Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MaximumCharacters)
        {
            throw new ArgumentException($"The issue text file cannot exceed {MaximumCharacters} characters.", nameof(text));
        }

        using var reader = new StringReader(text);
        var titleLine = reader.ReadLine();
        if (titleLine is null || !titleLine.StartsWith("Title:", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The issue file must start with 'Title: <issue title>'.", nameof(text));
        }

        var title = titleLine["Title:".Length..].Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new ArgumentException("The issue file title cannot be empty.", nameof(text));
        }

        var bodyLines = new List<string>();
        var bodyStarted = false;
        while (reader.ReadLine() is { } line)
        {
            if (!bodyStarted && line.Equals("Body:", StringComparison.OrdinalIgnoreCase))
            {
                bodyStarted = true;
                continue;
            }

            if (bodyStarted)
            {
                bodyLines.Add(line);
            }
        }

        var body = string.Join(Environment.NewLine, bodyLines).Trim();
        if (!bodyStarted || string.IsNullOrWhiteSpace(body))
        {
            throw new ArgumentException("The issue file must include a non-empty 'Body:' section.", nameof(text));
        }

        return new IssueTextFile(title, body);
    }
}

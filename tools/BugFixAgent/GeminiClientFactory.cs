using Google.GenAI;
using Google.GenAI.Types;

namespace PickleballBooking.BugFixAgent;

public static class GeminiClientFactory
{
    public static Client CreateClient(string apiKey, ClientOptions? clientOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);

        return new Client(
            apiKey: apiKey,
            httpOptions: new HttpOptions
            {
                RetryOptions = new HttpRetryOptions { Attempts = 1 }
            },
            clientOptions: clientOptions);
    }
}

public static class GeminiRequestErrorFormatter
{
    public static string Format(int? statusCode, string errorMessage, string apiKey)
    {
        ArgumentNullException.ThrowIfNull(errorMessage);
        ArgumentNullException.ThrowIfNull(apiKey);

        var safeMessage = errorMessage;
        if (apiKey.Length > 0)
        {
            safeMessage = safeMessage
                .Replace(Uri.EscapeDataString(apiKey), "[REDACTED]", StringComparison.Ordinal)
                .Replace(apiKey, "[REDACTED]", StringComparison.Ordinal);
        }

        var status = statusCode is > 0
            ? $"HTTP {statusCode.Value}"
            : "HTTP status unavailable";
        return $"Gemini request failed ({status}): {safeMessage}";
    }
}

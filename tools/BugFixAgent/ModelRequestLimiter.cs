using System.Net;
using System.Runtime.CompilerServices;
using Google.GenAI;
using Microsoft.Extensions.AI;

namespace PickleballBooking.BugFixAgent;

public sealed class ModelRequestLimiter
{
    public const int MaximumRequests = 20;

    private int _requestCount;

    public int RequestCount => Volatile.Read(ref _requestCount);

    public IChatClient Wrap(IChatClient innerClient)
    {
        ArgumentNullException.ThrowIfNull(innerClient);

        return new RequestCountingChatClient(innerClient, ReserveRequest);
    }

    private void ReserveRequest()
    {
        while (true)
        {
            var currentCount = Volatile.Read(ref _requestCount);
            if (currentCount >= MaximumRequests)
            {
                throw new ModelRequestLimitExceededException();
            }

            if (Interlocked.CompareExchange(ref _requestCount, currentCount + 1, currentCount) == currentCount)
            {
                return;
            }
        }
    }

    private sealed class RequestCountingChatClient(
        IChatClient innerClient,
        Action reserveRequest) : DelegatingChatClient(innerClient)
    {
        public override async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            reserveRequest();
            try
            {
                return await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
            }
            catch (ApiException exception) when (exception.StatusCode == 429)
            {
                throw new GeminiRateLimitException(exception.StatusCode, exception.Message);
            }
            catch (HttpRequestException exception)
                when (exception.StatusCode == HttpStatusCode.TooManyRequests)
            {
                throw new GeminiRateLimitException(
                    (int)HttpStatusCode.TooManyRequests,
                    exception.Message);
            }
        }

        public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            reserveRequest();
            try
            {
                return MapStreamingRateLimit(
                    base.GetStreamingResponseAsync(messages, options, cancellationToken),
                    cancellationToken);
            }
            catch (ApiException exception) when (exception.StatusCode == 429)
            {
                throw new GeminiRateLimitException(exception.StatusCode, exception.Message);
            }
            catch (HttpRequestException exception)
                when (exception.StatusCode == HttpStatusCode.TooManyRequests)
            {
                throw new GeminiRateLimitException(
                    (int)HttpStatusCode.TooManyRequests,
                    exception.Message);
            }
        }

        private static async IAsyncEnumerable<ChatResponseUpdate> MapStreamingRateLimit(
            IAsyncEnumerable<ChatResponseUpdate> response,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await using var enumerator = response.GetAsyncEnumerator(cancellationToken);
            while (true)
            {
                bool hasNext;
                try
                {
                    hasNext = await enumerator.MoveNextAsync().ConfigureAwait(false);
                }
                catch (ApiException exception) when (exception.StatusCode == 429)
                {
                    throw new GeminiRateLimitException(exception.StatusCode, exception.Message);
                }
                catch (HttpRequestException exception)
                    when (exception.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    throw new GeminiRateLimitException(
                        (int)HttpStatusCode.TooManyRequests,
                        exception.Message);
                }

                if (!hasNext)
                {
                    yield break;
                }

                yield return enumerator.Current;
            }
        }
    }
}

public sealed class ModelRequestLimitExceededException()
    : Exception($"The {ModelRequestLimiter.MaximumRequests}-request model limit was reached.")
{
}

public sealed class GeminiRateLimitException(int statusCode, string errorMessage)
    : Exception("Gemini rate limit reached. The run stopped without retrying.")
{
    public int StatusCode { get; } = statusCode;

    public string ErrorMessage { get; } = errorMessage;
}

public sealed class AgentRunTimeoutException()
    : Exception("The agent run exceeded its 15-minute time limit.")
{
}

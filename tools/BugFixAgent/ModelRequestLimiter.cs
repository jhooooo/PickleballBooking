using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using Google.GenAI;
using Microsoft.Extensions.AI;

namespace PickleballBooking.BugFixAgent;

public sealed class ModelRequestLimiter
{
    public const int MaximumRequests = 20;
    public const int RequestTimeoutSeconds = 90;

    private readonly TextWriter _requestOutput;
    private readonly TimeSpan _requestTimeout;
    private readonly Stopwatch _runStopwatch = Stopwatch.StartNew();
    private readonly object _outputLock = new();
    private int _requestCount;

    public ModelRequestLimiter(TextWriter? requestOutput = null, TimeSpan? requestTimeout = null)
    {
        _requestOutput = requestOutput ?? Console.Out;
        _requestTimeout = requestTimeout ?? TimeSpan.FromSeconds(RequestTimeoutSeconds);
        if (_requestTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(requestTimeout));
        }
    }

    public int RequestCount => Volatile.Read(ref _requestCount);

    public IChatClient Wrap(IChatClient innerClient)
    {
        ArgumentNullException.ThrowIfNull(innerClient);

        return new RequestCountingChatClient(innerClient, this);
    }

    private int ReserveRequest()
    {
        while (true)
        {
            var currentCount = Volatile.Read(ref _requestCount);
            if (currentCount >= MaximumRequests)
            {
                throw new ModelRequestLimitExceededException();
            }

            var nextCount = currentCount + 1;
            if (Interlocked.CompareExchange(ref _requestCount, nextCount, currentCount) == currentCount)
            {
                return nextCount;
            }
        }
    }

    private void LogRequestStarted(int requestNumber)
    {
        var elapsed = _runStopwatch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture);
        WriteRequestLog($"Gemini request #{requestNumber} starting (run elapsed {elapsed}s).");
    }

    private void LogRequestFinished(int requestNumber, string outcome, TimeSpan requestElapsed)
    {
        var elapsed = requestElapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture);
        var runElapsed = _runStopwatch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture);
        WriteRequestLog(
            $"Gemini request #{requestNumber} {outcome} after {elapsed}s (run elapsed {runElapsed}s).");
    }

    private void WriteRequestLog(string message)
    {
        lock (_outputLock)
        {
            _requestOutput.WriteLine(message);
            _requestOutput.Flush();
        }
    }

    private sealed class RequestCountingChatClient(
        IChatClient innerClient,
        ModelRequestLimiter limiter) : DelegatingChatClient(innerClient)
    {
        public override Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var requestNumber = limiter.ReserveRequest();
            return SendRequestAsync(
                requestNumber,
                token => base.GetResponseAsync(messages, options, token),
                cancellationToken);
        }

        public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var requestNumber = limiter.ReserveRequest();
            return SendStreamingRequestAsync(requestNumber, messages, options, cancellationToken);
        }

        private async Task<ChatResponse> SendRequestAsync(
            int requestNumber,
            Func<CancellationToken, Task<ChatResponse>> sendRequest,
            CancellationToken cancellationToken)
        {
            limiter.LogRequestStarted(requestNumber);
            var stopwatch = Stopwatch.StartNew();
            var outcome = "failed";
            using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            requestCancellation.CancelAfter(limiter._requestTimeout);

            try
            {
                var response = await sendRequest(requestCancellation.Token).ConfigureAwait(false);
                outcome = "completed";
                return response;
            }
            catch (OperationCanceledException)
                when (requestCancellation.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                outcome = "timed out";
                throw new ModelRequestTimeoutException(requestNumber, limiter._requestTimeout);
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
            finally
            {
                stopwatch.Stop();
                limiter.LogRequestFinished(requestNumber, outcome, stopwatch.Elapsed);
            }
        }

        private async IAsyncEnumerable<ChatResponseUpdate> SendStreamingRequestAsync(
            int requestNumber,
            IEnumerable<ChatMessage> messages,
            ChatOptions? options,
            CancellationToken cancellationToken,
            [EnumeratorCancellation] CancellationToken enumerationCancellationToken = default)
        {
            using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                enumerationCancellationToken);
            requestCancellation.CancelAfter(limiter._requestTimeout);

            limiter.LogRequestStarted(requestNumber);
            var stopwatch = Stopwatch.StartNew();
            var outcome = "failed";
            try
            {
                IAsyncEnumerable<ChatResponseUpdate> response;
                try
                {
                    response = base.GetStreamingResponseAsync(messages, options, requestCancellation.Token);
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

                await using var enumerator = response.GetAsyncEnumerator(requestCancellation.Token);
                while (true)
                {
                    bool hasNext;
                    try
                    {
                        hasNext = await enumerator.MoveNextAsync().ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                        when (requestCancellation.IsCancellationRequested
                            && !cancellationToken.IsCancellationRequested
                            && !enumerationCancellationToken.IsCancellationRequested)
                    {
                        outcome = "timed out";
                        throw new ModelRequestTimeoutException(requestNumber, limiter._requestTimeout);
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
                        outcome = "completed";
                        yield break;
                    }

                    yield return enumerator.Current;
                }
            }
            finally
            {
                stopwatch.Stop();
                limiter.LogRequestFinished(requestNumber, outcome, stopwatch.Elapsed);
            }
        }
    }
}

public sealed class ModelRequestLimitExceededException()
    : Exception($"The {ModelRequestLimiter.MaximumRequests}-request model limit was reached.")
{
}

public sealed class ModelRequestTimeoutException(int requestNumber, TimeSpan timeout)
    : Exception(
        $"Gemini request #{requestNumber} exceeded the {timeout.TotalSeconds.ToString("0.##", CultureInfo.InvariantCulture)}-second timeout. The run stopped without retrying.")
{
    public int RequestNumber { get; } = requestNumber;

    public TimeSpan Timeout { get; } = timeout;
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

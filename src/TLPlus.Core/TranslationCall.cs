using System.Net;
using System.Net.Http.Headers;

namespace TLPlus.Core;

internal sealed record TranslationResult(string? Text, string? Error, RetryConditionHeaderValue? RateLimit = null,
    bool OutputLimit = false);

// Workers receive only the translator, the request snapshot and their own token.
// The framework polls the task. No continuation calls back into a session.
internal sealed class TranslationCall : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    public readonly Task<TranslationResult> Work;
    public readonly long Started;
    public bool Cancelled { get; private set; }

    public TranslationCall(ITranslator translator, TranslationRequest request, long started, RecordedAttempt? attempt)
    {
        Started = started;
        var token = stop.Token;
        Work = Task.Run(async () =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                var text = attempt != null && translator is OpenAiTranslator api
                    ? await api.TranslateAsync(request, token, attempt).ConfigureAwait(false)
                    : await translator.TranslateAsync(request, token).ConfigureAwait(false);
                attempt?.Publish("translator_result");
                return new TranslationResult(text, null);
            }
            catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.TooManyRequests)
            {
                attempt?.Publish("rate_limit");
                var retry = (error as RateLimitException)?.RetryAfter ?? new RetryConditionHeaderValue(TimeSpan.Zero);
                return new TranslationResult(null, TranslationFailure.Describe(error), retry);
            }
            catch (Exception error)
            {
                attempt?.Publish(error is System.Text.Json.JsonException ? "invalid_json" : "request_failed");
                return new TranslationResult(null, TranslationFailure.Describe(error), OutputLimit: error is OutputLimitException);
            }
        });
    }

    public void Cancel()
    {
        if (Cancelled) return;
        Cancelled = true;
        _ = CancelAndDisposeAsync();
    }

    // Never block a frame on cancellation callbacks or dispose the source under a late worker.
    private async Task CancelAndDisposeAsync()
    {
        try { await stop.CancelAsync().ConfigureAwait(false); }
        catch (AggregateException) { /* A translator's cancellation callback failed. */ }
        await Work.ConfigureAwait(false);
        stop.Dispose();
    }

    public void Dispose()
    {
        if (Cancelled) return;
        if (Work.IsCompleted) stop.Dispose();
        else Cancel();
    }
}

// One cooldown for all API starts in this session. Convert HTTP dates to a duration
// once so subsequent wall-clock corrections cannot shorten a provider's delay.
internal sealed class TranslationBackoff(TimeProvider clock)
{
    private const int MaxFallbackSeconds = 8;
    private int fallbackSeconds;
    private long started;
    private TimeSpan delay;

    public TimeSpan Remaining => delay == TimeSpan.Zero ? TimeSpan.Zero : delay - clock.GetElapsedTime(started);

    public void Limit(RetryConditionHeaderValue retry)
    {
        var remaining = Remaining;
        // Concurrent 429s share one backoff step. A later or longer provider
        // deadline can extend the pause but can never shorten it.
        if (remaining <= TimeSpan.Zero)
            fallbackSeconds = Math.Clamp(fallbackSeconds * 2, 1, MaxFallbackSeconds);
        var requested = retry.Delta ?? (retry.Date!.Value - clock.GetUtcNow());
        if (requested <= TimeSpan.Zero) requested = TimeSpan.FromSeconds(fallbackSeconds);
        if (requested <= remaining) return;
        started = clock.GetTimestamp();
        delay = requested;
    }

    public void Success()
    {
        if (Remaining <= TimeSpan.Zero)
        {
            fallbackSeconds = 0;
            delay = TimeSpan.Zero;
        }
    }
}

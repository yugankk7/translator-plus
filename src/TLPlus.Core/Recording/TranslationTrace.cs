using System.Diagnostics;
using System.Text.Json;

namespace TLPlus.Core;

// Only the framework owns a trace. A worker can publish once into its own attempt slot.
// Sealing a slot never waits for an in-flight HTTP call or observes a partially built response.
internal sealed class TranslationTrace
{
    private readonly RecordingWriter writer;
    private readonly TimeProvider clock;
    private readonly long created;
    private bool finished;
    private long? backoffStart;
    public readonly Guid Id = Guid.NewGuid();
    public readonly Guid Session;
    public readonly long Sequence;
    public readonly DateTimeOffset Timestamp;
    public readonly ChatChannel Channel;
    public readonly TranslationRequest Input;
    public readonly int Omitted;
    public string? Original { get; private set; }

    public void SetOriginal(string original)
    {
        if (original == Input.Text || original.Length > 1500) return;
        int bytes = 32 + 2 * original.Length;
        if (!writer.Reserve(bytes)) return;
        Cost += bytes;
        Original = original;
    }
    public readonly List<RecordedAttempt> Attempts = [];
    public int Cost { get; private set; }
    public string Source = "none";
    public string? Candidate, Display, ValidationError, Reason;
    public string Outcome = "";
    public long? QueueMs, ReadyMs;
    public long BackoffMs, TotalMs;
    private long Elapsed => (long)clock.GetElapsedTime(created).TotalMilliseconds;

    private TranslationTrace(RecordingWriter writer, TimeProvider clock, long created, Guid session,
        long sequence, ChatChannel channel, TranslationRequest input, int excluded, int cost)
    {
        this.writer = writer;
        this.clock = clock;
        this.created = created;
        Timestamp = clock.GetUtcNow();
        Session = session;
        Sequence = sequence;
        Channel = channel;
        Input = excluded == 0 ? input : input with
        {
            Context = input.Context.Where((_, index) => (excluded & (1 << index)) == 0).ToArray()
        };
        Omitted = input.Context.Count - Input.Context.Count;
        Cost = cost;
    }

    public static TranslationTrace? Begin(RecordingWriter writer, TimeProvider clock, long created,
        Guid session, long sequence, ChatChannel channel, TranslationRequest input, int excluded)
    {
        if (channel == ChatChannel.Tell || writer.Stopped) return null;
        // Includes object overhead, both attempt slots and the maximum validated local candidate.
        int cost = 4608 + 2 * (input.Text.Length + input.SourceLanguage.Length + input.TargetLanguage.Length);
        // Retain the actual request and a separate local display for protected payments.
        if (input.ProtectedSource is { } masked) cost += 32 + 2 * masked.Length;
        if (channel == ChatChannel.PartyFinder || input.Text.Contains('万') ||
            input.Text.Contains("<se.", StringComparison.OrdinalIgnoreCase)) cost += 3040;
        foreach (var text in input.Context) cost += 32 + 2 * text.Length;
        foreach (var text in input.Glossary) cost += 32 + 2 * text.Length;
        if (writer.Reserve(cost))
            return new(writer, clock, created, session, sequence, channel, input, excluded, cost);
        writer.Drop();
        return null;
    }

    public void Waiting() => backoffStart ??= Elapsed;

    private void Dispatched()
    {
        long now = Elapsed;
        QueueMs ??= now;
        if (backoffStart is long start) BackoffMs += now - start;
        backoffStart = null;
    }

    public RecordedAttempt Start()
    {
        Dispatched();
        Source = "api";
        var attempt = new RecordedAttempt(writer, clock.GetUtcNow());
        Attempts.Add(attempt);
        return attempt;
    }

    public void Ready(string? source, string? candidate, string? error, string? display = null)
    {
        Dispatched();
        ReadyMs = Elapsed;
        if (source != null) Source = source;
        Candidate = candidate;
        Display = display;
        ValidationError = error;
    }

    public void Finish(string outcome, string? reason = null)
    {
        if (finished) return;
        finished = true;
        Outcome = outcome;
        Reason = reason;
        TotalMs = Elapsed;
        if (backoffStart is long start) BackoffMs += TotalMs - start;
        foreach (var attempt in Attempts) Cost += attempt.Seal();
        writer.Submit(this);
    }
}

internal sealed record AttemptData(string? Model, int? Http, long? ApiMs, string Parser,
    RecordingJson.Projection? Response = null, int Cost = 0, double? RetryAfterMs = null, long? ResponseBytes = null);

internal sealed class RecordedAttempt(RecordingWriter writer, DateTimeOffset started)
{
    private static readonly AttemptData Closed = new(null, null, null, "interrupted");
    private AttemptData? published;
    private long start;
    private volatile string? model;
    private int? http;
    private long? apiMs, responseBytes;
    public DateTimeOffset Started => started;
    public AttemptData Data { get; private set; } = Closed;
    public string? Failure;
    public bool Retried;

    public void Sending(string modelId)
    {
        if (Volatile.Read(ref published) != null) return;
        start = Stopwatch.GetTimestamp();
        model = modelId;
    }

    public void Received(int status, long? bytes)
    {
        if (Volatile.Read(ref published) != null) return;
        http = status;
        responseBytes = bytes;
        apiMs = (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    public void Publish(string parser, JsonDocument? body = null, int length = 0, double? retryMs = null)
    {
        if (Volatile.Read(ref published) != null) return;
        var summary = new AttemptData(model, http, apiMs ?? (start == 0 ? null :
            (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds), parser, RetryAfterMs: retryMs, ResponseBytes: responseBytes);
        if (body == null || length > 256 * 1024)
        {
            Interlocked.CompareExchange(ref published, summary, null);
            return;
        }
        // Include the capped item/content projection as well as the retained UTF-16 text.
        int cost = 2048 + length * 2 + Math.Min(length * 4, 16384);
        if (!writer.Reserve(cost))
        {
            Interlocked.CompareExchange(ref published, summary with { Parser = "capture_limit" }, null);
            writer.Drop();
            return;
        }
        // Only the allowlisted projection crosses into recorder storage. Never retain raw HTTP data.
        try
        {
            var response = RecordingJson.Project(body.RootElement);
            summary = summary with { Response = response, Cost = cost };
        }
        catch (Exception) { summary = summary with { Parser = "invalid_json", Cost = cost }; }
        if (Interlocked.CompareExchange(ref published, summary, null) != null) writer.Release(cost);
    }

    public int Seal()
    {
        Data = Interlocked.Exchange(ref published, Closed) ?? (model is string id
            ? new AttemptData(id, null, (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds, "interrupted")
            : Closed);
        return Data.Cost;
    }
}

namespace TLPlus.Core;

// Party and Say keep their existing persisted values. CWLS numbers are slots
// in the character's game settings, independent of the currently active tab.
public enum ChatChannel { Party = 0, Say = 1, Cwls1, Cwls2, Cwls3, Cwls4, Cwls5, Cwls6, Cwls7, Cwls8 }

public static class ChatChannels
{
    public static int? CwlsSlot(this ChatChannel channel) =>
        channel is >= ChatChannel.Cwls1 and <= ChatChannel.Cwls8
            ? channel - ChatChannel.Cwls1 + 1 : null;

    public static string Label(this ChatChannel channel) =>
        channel.CwlsSlot() is int slot ? $"CWLS {slot}" : channel.ToString();
}

// All port calls occur on the framework thread, after the adapter checks the session.
public interface IChatPort
{
    void ShowLocal(ChatChannel channel, string speaker, string translation);
    void SendExplicit(ChatChannel destination, string translation);
    void ShowError(string message);
}

// One instance per character, party, location and settings snapshot. Only the
// translation task runs off-thread. No worker can access a game service or send.
public sealed class TranslationEngine(ITranslator translator, IChatPort chat,
    TranslationSettings settings, TimeProvider clock) : IDisposable
{
    private static readonly string[] Glossary =
    [
        "軽減 = mitigation", "暗黒 = Dark Knight / DRK", "飯 = raid food",
        "1飯 = a food buff duration", "ギブ = vote abandon", "消化 = weekly reclears",
        "練習 = practice/prog", "安定 = consistent", "傭兵 = mercenary",
        "w / www = casual laughter", "お疲れ様でした = polite end-of-session thanks"
    ];

    private sealed record Job(ChatChannel Channel, string? Speaker, TranslationRequest Request, long Created);
    private readonly Queue<Job> incoming = new();
    private readonly Queue<string> partyContext = new();
    private readonly Queue<(ChatChannel Channel, string Speaker, string Text, long Time)> recent = new();
    private readonly CancellationTokenSource stop = new();
    private Job? outgoing;
    private Job? active;
    private sealed record Outcome(string? Text, string? Error);
    private Task<Outcome>? work;
    private long? lastStart;
    private long? lastError;
    private bool disposed;

    public bool HasOutgoing => outgoing != null || active?.Request.Direction == Direction.Outgoing;

    public bool Incoming(ChatChannel channel, string speaker, string text)
    {
        if (disposed || incoming.Count >= 8 || !settings.ListensTo(channel) ||
            string.IsNullOrWhiteSpace(speaker) || speaker.Length > 100 || !ChatText.IsSafeLocal(speaker) ||
            text.Length > 1000 || !ChatText.IsSafeLocal(text) || !settings.MatchesSource(text))
            return false;

        var now = clock.GetTimestamp();
        while (recent.TryPeek(out var entry) && clock.GetElapsedTime(entry.Time, now).TotalSeconds >= 5)
            recent.Dequeue();
        if (recent.Any(x => x.Channel == channel && x.Speaker == speaker && x.Text == text)) return false;
        if (recent.Count == 32) recent.Dequeue();
        recent.Enqueue((channel, speaker, text, now));

        incoming.Enqueue(new(channel, speaker, new(Direction.Incoming, text, settings.ReadLanguage,
            Context(channel), Glossary, settings.IncomingSource), now));
        if (channel == ChatChannel.Party)
        {
            if (partyContext.Count == 6) partyContext.Dequeue();
            partyContext.Enqueue(text);
        }
        return true;
    }

    // Only the /tl handler may enqueue an outgoing job. Reserve a priority slot
    // so a burst of incoming messages cannot displace or duplicate a command.
    public void Outgoing(string text)
    {
        if (disposed) return;
        if (HasOutgoing)
            chat.ShowError("Another /tl is pending. This command was skipped.");
        else if (!ChatText.IsSafeOutgoing(text) || !Enum.IsDefined(settings.Destination))
            chat.ShowError("Use /tl followed by a single plain message (450 UTF-8 bytes maximum).");
        else
            outgoing = new(settings.Destination, null, new(Direction.Outgoing, text, settings.WriteLanguage,
                Context(settings.Destination), Glossary, "auto"), clock.GetTimestamp());
    }

    private string[] Context(ChatChannel channel) => channel == ChatChannel.Party ? partyContext.ToArray() : [];

    public void Tick()
    {
        if (disposed || work is { IsCompleted: false }) return;
        if (work != null)
        {
            var job = active!;
            var result = work.GetAwaiter().GetResult();
            // Consume the result before any game call. A failed send may already
            // have reached the server and must never be retried.
            active = null;
            work = null;
            Deliver(job, result);
            return;
        }

        if (lastStart is long last && clock.GetElapsedTime(last).TotalSeconds < 1) return;
        var next = outgoing;
        outgoing = null;
        while (next == null && incoming.TryDequeue(out var item))
            if (!Expired(item)) next = item;
        if (next == null) return;
        if (Expired(next))
        {
            chat.ShowError("Translation expired. Nothing was sent.");
            return;
        }

        lastStart = clock.GetTimestamp();
        active = next;
        var request = next.Request;
        var token = stop.Token;
        work = Task.Run(async () =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                return new Outcome(await translator.TranslateAsync(request, token).ConfigureAwait(false), null);
            }
            catch (Exception error) { return new Outcome(null, TranslationFailure.Describe(error)); }
        });
    }

    private bool Expired(Job job) => clock.GetElapsedTime(job.Created).TotalSeconds >= 30;

    private void Deliver(Job job, Outcome outcome)
    {
        var result = outcome.Text;
        if (job.Request.Direction == Direction.Incoming)
        {
            if (Expired(job)) return;
            if (result != null && ChatText.IsSafeLocal(result))
                chat.ShowLocal(job.Channel, job.Speaker!, result);
            else if (lastError == null || clock.GetElapsedTime(lastError.Value).TotalSeconds >= 30)
            {
                lastError = clock.GetTimestamp();
                chat.ShowError($"Incoming {job.Channel.Label()}: {outcome.Error ?? "Unsafe translation hidden."}");
            }
            return;
        }

        var reason = Expired(job) ? "Translation expired."
            : outcome.Error ?? (result == null || !ChatText.IsSafeOutgoing(result)
                ? "Unsafe, empty or oversized translation."
                : job.Request.TargetLanguage.Equals("Japanese", StringComparison.OrdinalIgnoreCase) &&
                  !ChatText.ContainsJapanese(result) ? "No Japanese script in the translation." : null);
        if (reason != null || result == null)
        {
            chat.ShowError($"/tl to {job.Channel.Label()}: {reason} Nothing was sent.");
            return;
        }

        try { chat.SendExplicit(job.Channel, result); }
        catch (Exception) { chat.ShowError("Chat submission failed or is uncertain. Check chat. No retry."); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        stop.Cancel();
        stop.Dispose();
        incoming.Clear();
        recent.Clear();
        partyContext.Clear();
        active = outgoing = null;
        work = null;
    }
}

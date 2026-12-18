namespace TLPlus.Core;

// Party and Say keep their existing persisted values. CWLS numbers are slots
// in the character's game settings, independent of the currently active tab.
public enum ChatChannel
{
    Party = 0, Say = 1, Cwls1, Cwls2, Cwls3, Cwls4, Cwls5, Cwls6, Cwls7, Cwls8,
    // Receive-only. Never add these to the outgoing command list.
    Shout, Yell, Alliance, FreeCompany, NoviceNetwork, PvpTeam,
    Ls1, Ls2, Ls3, Ls4, Ls5, Ls6, Ls7, Ls8, Emote, Tell, Npc, Game, PartyFinder
}

public static class ChatChannels
{
    public static bool CanSend(this ChatChannel channel) =>
        channel is ChatChannel.Party or ChatChannel.Say || channel.CwlsSlot() != null;

    public static int? CwlsSlot(this ChatChannel channel) =>
        channel is >= ChatChannel.Cwls1 and <= ChatChannel.Cwls8
            ? channel - ChatChannel.Cwls1 + 1 : null;

    public static string Label(this ChatChannel channel) =>
        channel switch
        {
            >= ChatChannel.Ls1 and <= ChatChannel.Ls8 => $"LS {channel - ChatChannel.Ls1 + 1}",
            ChatChannel.FreeCompany => "FC",
            ChatChannel.NoviceNetwork => "Novice Network",
            ChatChannel.PvpTeam => "PvP Team",
            ChatChannel.Npc => "NPC",
            ChatChannel.PartyFinder => "PF",
            _ => channel.CwlsSlot() is int slot ? $"CWLS {slot}" : channel.ToString()
        };
}

// Keep the native log kind and speaker on the local job, outside the API request and cache.
public readonly record struct LocalTranslation(ChatChannel Channel, string Speaker, string Original,
    string Translation, ushort? LogKind);

// All port calls occur on the framework thread, after the adapter checks the session.
public interface IChatPort
{
    void ShowLocal(LocalTranslation line);
    void SendExplicit(ChatChannel destination, string translation);
    void ShowError(string message);
}

// One instance per character, party, location and settings snapshot. Only the
// translation task runs off-thread. No worker can access a game service or send.
public sealed class TranslationEngine(ITranslator translator, IChatPort chat,
    TranslationSettings settings, TimeProvider clock) : IDisposable
{
    private readonly SessionMemory memory = new(clock, settings);
    private sealed record Job(ChatChannel Channel, string? Speaker, TranslationRequest Request, long Created,
        ushort? LogKind = null);
    private readonly Queue<Job> incoming = new();
    private readonly Queue<(ChatChannel Channel, string Speaker, string Text, long Time)> recent = new();
    private readonly CancellationTokenSource stop = new();
    private CancellationTokenSource? outgoingStop;
    private Job? outgoing;
    private Job? listing;
    private Job? active;
    private sealed record Outcome(string? Text, string? Error, bool Reused = false);
    private Task<Outcome>? work;
    private long? lastStart;
    private long? lastError;
    private long lastPrune = clock.GetTimestamp();
    private bool disposed;

    public bool HasOutgoing => outgoing != null || active?.Request.Direction == Direction.Outgoing;

    public bool Incoming(ChatChannel channel, string speaker, string text, ushort? logKind = null)
    {
        if (disposed || incoming.Count >= 8 || !settings.ListensTo(channel) ||
            string.IsNullOrWhiteSpace(speaker) || speaker.Length > 100 || !ChatText.IsSafeLocal(speaker) ||
            text.Length > 1000 || !ChatText.IsSafeLocal(text) || !settings.MatchesSource(text))
            return false;

        var now = clock.GetTimestamp();
        TrimDuplicates(now);
        if (recent.Any(x => x.Channel == channel && x.Speaker == speaker && x.Text == text)) return false;
        if (recent.Count == 32) recent.Dequeue();
        recent.Enqueue((channel, speaker, text, now));

        var terms = RaidLanguage.RelevantTerms(text);
        var source = settings.EffectiveSource;
        var context = JapaneseChat.NeedsContext(source, text, terms) ? memory.Snapshot(channel, now) : [];
        incoming.Enqueue(new(channel, speaker, new(Direction.Incoming, text, settings.ReadLanguage,
            context, terms, source), now, logKind));
        memory.RememberIncoming(channel, text, now);
        return true;
    }

    // A click is a one-off read, independent of chat subscriptions and conversation history.
    public void TranslateListing(string recruiter, string description)
    {
        if (disposed) return;
        if (listing != null || active?.Channel == ChatChannel.PartyFinder)
            chat.ShowError("A Party Finder translation is already pending.");
        else if (description.Length > 1000 || !ChatText.IsSafeLocal(description))
            chat.ShowError("Cannot read this Party Finder description.");
        else
        {
            if (recruiter.Length > 100 || !ChatText.IsSafeLocal(recruiter))
                recruiter = ChatChannel.PartyFinder.Label();
            listing = new(ChatChannel.PartyFinder, recruiter, new(Direction.Incoming, description,
                settings.ReadLanguage, [], RaidLanguage.RelevantTerms(description)), clock.GetTimestamp());
        }
    }

    // Only the /tl handler may enqueue an outgoing job. Reserve a priority slot
    // so a burst of incoming messages cannot displace or duplicate a command.
    public bool Outgoing(ChatChannel destination, string text)
    {
        if (disposed) return false;
        if (HasOutgoing)
            chat.ShowError("Another /tl is pending. This command was skipped.");
        else if (!destination.CanSend())
            chat.ShowError("Unsupported chat channel. Nothing was sent.");
        else if (!ChatText.IsSafeOutgoing(text))
            chat.ShowError("Use /tl followed by a single plain message (450 UTF-8 bytes maximum).");
        else
        {
            var now = clock.GetTimestamp();
            outgoing = new(destination, null, new(Direction.Outgoing, text, settings.WriteLanguage,
                memory.Snapshot(destination, now), RaidLanguage.RelevantTerms(text)), now);
            return true;
        }
        return false;
    }

    public void CancelOutgoing()
    {
        outgoing = null;
        if (active?.Request.Direction != Direction.Outgoing) return;
        // Drain the worker as usual, even if the translator ignores cancellation.
        // Detach its job first so a late result cannot be cached or delivered.
        active = null;
        outgoingStop?.Cancel();
    }

    private void TrimDuplicates(long now)
    {
        while (recent.TryPeek(out var entry) && clock.GetElapsedTime(entry.Time, now).TotalSeconds >= 5)
            recent.Dequeue();
    }

    public void Tick()
    {
        if (disposed) return;
        if (clock.GetElapsedTime(lastPrune).TotalSeconds >= 5)
        {
            lastPrune = clock.GetTimestamp();
            TrimDuplicates(lastPrune);
            memory.Prune(lastPrune);
        }
        if (work is { IsCompleted: false }) return;
        if (work != null)
        {
            var job = active;
            var result = work.GetAwaiter().GetResult();
            // Consume the result before any game call. A failed send may already
            // have reached the server and must never be retried.
            active = null;
            work = null;
            outgoingStop?.Dispose();
            outgoingStop = null;
            if (job != null) Deliver(job, result);
            return;
        }

        if (lastStart is long last && clock.GetElapsedTime(last).TotalSeconds < 1) return;
        var next = outgoing;
        outgoing = null;
        if (next == null)
        {
            next = listing;
            listing = null;
        }
        while (next == null && incoming.TryDequeue(out var item))
            if (!Expired(item)) next = item;
        if (next == null) return;
        if (Expired(next))
        {
            chat.ShowError("Translation expired. Nothing was sent.");
            return;
        }

        if (JapaneseChat.LocalEnglish(next.Request) is string local)
        {
            Deliver(next, new Outcome(local, null, Reused: true));
            return;
        }
        lastStart = clock.GetTimestamp();
        if (memory.Find(next.Channel, next.Request) is string cached)
        {
            Deliver(next, new Outcome(cached, null, Reused: true));
            return;
        }
        active = next;
        var request = next.Request;
        if (request.Direction == Direction.Outgoing)
            outgoingStop = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        var token = outgoingStop?.Token ?? stop.Token;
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

    private static string? Validate(Job job, string? result)
    {
        bool sending = job.Request.Direction == Direction.Outgoing;
        if (result == null || !(sending ? ChatText.IsSafeOutgoing(result) : ChatText.IsSafeLocal(result)))
            return "Unsafe, empty or oversized translation.";
        if (sending && job.Request.TargetLanguage.Equals("Japanese", StringComparison.OrdinalIgnoreCase) &&
            !ChatText.ContainsJapanese(result))
            return "No Japanese script in the translation.";
        // A short callout should never expand into a paragraph of invented instructions.
        int length = job.Request.Text.Trim().Length;
        if (length <= 12 && result.Trim().Length > 24 + 6 * length)
            return "Translation is unusually long for this message.";
        if (!RaidLanguage.PreservesAssignments(job.Request.Text, result))
            return "Numbers or roles changed.";
        return null;
    }

    private void Deliver(Job job, Outcome outcome)
    {
        var incomingJob = job.Request.Direction == Direction.Incoming;
        var expired = Expired(job);
        if (expired && incomingJob && job.Channel != ChatChannel.PartyFinder) return;
        var result = outcome.Text;
        var reason = expired ? "Translation expired." : outcome.Error ?? Validate(job, result);
        if (reason != null || result == null)
        {
            if (!incomingJob)
                chat.ShowError($"/tl to {job.Channel.Label()}: {reason} Nothing was sent.");
            else if (job.Channel == ChatChannel.PartyFinder)
                chat.ShowError($"Party Finder: {reason}");
            else if (lastError == null || clock.GetElapsedTime(lastError.Value).TotalSeconds >= 30)
            {
                lastError = clock.GetTimestamp();
                chat.ShowError($"Incoming {job.Channel.Label()}: {reason}");
            }
            return;
        }

        if (!outcome.Reused) memory.Store(job.Channel, job.Request, result);
        if (incomingJob)
        {
            chat.ShowLocal(new(job.Channel, job.Speaker!, job.Request.Text, result, job.LogKind));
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
        outgoingStop?.Dispose();
        stop.Dispose();
        incoming.Clear();
        recent.Clear();
        memory.Clear();
        active = outgoing = listing = null;
        work = null;
    }
}

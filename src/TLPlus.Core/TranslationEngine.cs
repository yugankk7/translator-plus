using System.Text;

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

// The game adapter can still decline delivery at its last session or destination check.
// Keep the original IChatPort surface for external translators and benchmarks.
internal interface IVerifiedChatPort
{
    bool TryShowLocal(LocalTranslation line);
    bool TrySendExplicit(ChatChannel destination, string translation);
}

// One instance per character, party, location and settings snapshot. Only the
// translation task runs off-thread. No worker can access a game service or send.
public sealed class TranslationEngine(ITranslator translator, IChatPort chat,
    TranslationSettings settings, TimeProvider clock) : IDisposable
{
    public const int MaxConcurrentIncoming = 4;
    public const int IncomingQueueCapacity = 32;
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);
    private const int MaxIncomingRetries = 1;

    internal LanguageBook Book { get; init; } = LanguageBook.Default;
    internal Encounter Duty { get; set; }

    private TranslationRequest Request(ChatChannel channel, Direction direction, string text, string source,
        string target, string[] context, string? normalized = null, string[]? recent = null)
    {
        var match = Book.Select(normalized ?? text.Normalize(NormalizationForm.FormKC), channel, direction,
            source, target, context, channel == ChatChannel.Party ? Duty : Encounter.Any, recent: recent);
        bool protect = direction == Direction.Incoming && match.Local == null &&
            channel is ChatChannel.Party or ChatChannel.PartyFinder &&
            target.Equals("English", StringComparison.OrdinalIgnoreCase);
        return new(direction, text, target, context, match.Hints, source)
        {
            Selection = match,
            IsPartyFinder = channel == ChatChannel.PartyFinder,
            ProtectedSource = protect ? Payment.Protect(text) : null
        };
    }

    private sealed record Job(ChatChannel Channel, string? Speaker, TranslationRequest Request, long Created,
        ushort? LogKind = null)
    {
        public readonly SessionMemory.Key Key = SessionMemory.CacheKey(Channel, Request);
        public readonly string? Local = Request.Selection?.Local;
        public TranslationCall? Call;
        public TranslationResult? Result;
        public int Retries;
        public TranslationTrace? Trace;
        public bool Automatic => Request.Direction == Direction.Incoming && Channel != ChatChannel.PartyFinder;
    }

    private readonly SessionMemory memory = new(clock, settings);
    private readonly TranslationBackoff backoff = new(clock);
    // The FIFO is also the reorder buffer. A ready line waiting behind a slow
    // predecessor counts against queue space, so retained text stays bounded.
    private readonly Queue<Job> incoming = new();
    private readonly List<Job> active = new(MaxConcurrentIncoming + 1);
    private readonly Queue<(ChatChannel Channel, string Speaker, string Text, long Time)> recent = new();
    private Job? outgoing;
    private Job? listing;
    private long? lastError;
    private long lastPrune = clock.GetTimestamp();
    private bool disposed;

    private RecordingWriter? recorder;
    private Guid recordingSession;
    private long sequence;

    internal Guid RecordingSession => recordingSession;

    internal void SetRecorder(RecordingWriter? next)
    {
        if (recorder == next) return;
        if (recorder != null) EndTraces("recording_stopped");
        recorder = next;
        recordingSession = next == null ? Guid.Empty : Guid.NewGuid();
        sequence = 0;
    }

    private void EndTraces(string outcome)
    {
        void End(Job? job)
        {
            if (job == null) return;
            job.Trace?.Finish(outcome, outcome == "cancelled" ? "session_ended" : null);
            job.Trace = null;
        }
        foreach (var job in incoming) End(job);
        End(listing);
        End(outgoing);
    }

    private Job Observe(Job job, int excluded = 0)
    {
        if (recorder != null && job.Channel != ChatChannel.Tell)
            job.Trace = TranslationTrace.Begin(recorder, clock, job.Created, recordingSession,
                ++sequence, job.Channel, job.Request, excluded);
        return job;
    }

    private void Skipped(ChatChannel channel, string text, string reason, Direction direction = Direction.Incoming)
    {
        if (recorder == null || channel == ChatChannel.Tell) return;
        bool sending = direction == Direction.Outgoing;
        var request = new TranslationRequest(direction, text, sending ? settings.WriteLanguage : settings.ReadLanguage,
            [], [], sending || channel == ChatChannel.PartyFinder ? "auto" : settings.EffectiveSource);
        TranslationTrace.Begin(recorder, clock, clock.GetTimestamp(), recordingSession, ++sequence, channel,
            request, 0)?.Finish("skipped", reason);
    }

    public bool HasOutgoing => outgoing != null;

    private bool QueueFull => incoming.Count >= IncomingQueueCapacity &&
        incoming.Count(job => job.Call == null) >= IncomingQueueCapacity;

    public bool Incoming(ChatChannel channel, string speaker, string text, ushort? logKind = null) =>
        Incoming(channel, speaker, text, logKind, recordingSession);

    internal bool Incoming(ChatChannel channel, string speaker, string text, ushort? logKind, Guid consent)
    {
        if (disposed || !settings.ListensTo(channel) ||
            string.IsNullOrWhiteSpace(speaker) || speaker.Length > 100 || !ChatText.IsSafeLocal(speaker) ||
            text.Length > 1000 || !ChatText.IsSafeLocal(text) || !settings.MatchesSource(text))
            return false;

        if (QueueFull)
        {
            if (consent == recordingSession) Skipped(channel, text, "queue_full");
            return false;
        }
        var now = clock.GetTimestamp();
        TrimDuplicates(now);
        if (recent.Any(x => x.Channel == channel && x.Speaker == speaker && x.Text == text))
        {
            if (consent == recordingSession) Skipped(channel, text, "duplicate");
            return false;
        }
        if (recent.Count == 32) recent.Dequeue();
        recent.Enqueue((channel, speaker, text, now));

        var normalized = text.Normalize(NormalizationForm.FormKC);
        var source = settings.EffectiveSource;
        // Local encounter inference may inspect permitted lines even when the
        // original privacy gate excludes them from the provider request.
        var recentLines = memory.Snapshot(channel, now, recordingSession, out int excluded);
        var context = LanguageBook.NeedsHistory(normalized, source) ? recentLines : [];
        if (context.Length == 0) excluded = 0;
        var job = new Job(channel, speaker, Request(channel, Direction.Incoming, text, source,
            settings.ReadLanguage, context, normalized, recentLines), now, logKind);
        incoming.Enqueue(consent == recordingSession ? Observe(job, excluded) : job);
        memory.RememberIncoming(channel, text, now, consent);
        return true;
    }

    // A click is a one-off read, independent of chat subscriptions and conversation history.
    public void TranslateListing(string recruiter, string description)
    {
        if (disposed) return;
        if (listing != null)
        {
            if (recorder != null && description.Length <= 1000 && ChatText.IsSafeLocal(description))
                Skipped(ChatChannel.PartyFinder, description, "listing_pending");
            chat.ShowError("A Party Finder translation is already pending.");
        }
        else if (description.Length > 1000 || !ChatText.IsSafeLocal(description))
            chat.ShowError("Cannot read this Party Finder description.");
        else
        {
            if (recruiter.Length > 100 || !ChatText.IsSafeLocal(recruiter))
                recruiter = ChatChannel.PartyFinder.Label();
            listing = Observe(new(ChatChannel.PartyFinder, recruiter, Request(ChatChannel.PartyFinder,
                Direction.Incoming, description, "auto", settings.ReadLanguage, []), clock.GetTimestamp()));
        }
    }

    // Only the /tl handler may enqueue an outgoing job. Reserve a priority slot
    // so a burst of incoming messages cannot displace or duplicate a command.
    public bool Outgoing(ChatChannel destination, string text) => Outgoing(destination, text, text);

    internal bool Outgoing(ChatChannel destination, string text, string original)
    {
        if (disposed) return false;
        if (HasOutgoing)
        {
            if (recorder != null && destination.CanSend() && ChatText.IsSafeOutgoing(text))
                Skipped(destination, text, "outgoing_pending", Direction.Outgoing);
            chat.ShowError("Another /tl is pending. This command was skipped.");
        }
        else if (!destination.CanSend())
            chat.ShowError("Unsupported chat channel. Nothing was sent.");
        else if (!ChatText.IsSafeOutgoing(text))
            chat.ShowError("Use /tl followed by a single plain message (450 UTF-8 bytes maximum).");
        else
        {
            var now = clock.GetTimestamp();
            var context = memory.Snapshot(destination, now, recordingSession, out int excluded);
            outgoing = Observe(new(destination, null, Request(destination, Direction.Outgoing,
                text, "auto", settings.WriteLanguage, context), now), excluded);
            if (outgoing.Trace != null) outgoing.Trace.SetOriginal(original);
            return true;
        }
        return false;
    }

    public void CancelOutgoing()
    {
        outgoing?.Trace?.Finish("cancelled", "destination_changed");
        outgoing?.Call?.Cancel();
        outgoing = null;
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
        Collect();

        // A command owns a separate slot even under full load. A manual PF
        // translation gets the next incoming slot before automatic chat.
        AdvanceManual(ref outgoing);
        if (disposed) return;
        AdvanceManual(ref listing);
        if (disposed) return;

        foreach (var job in incoming)
            Dispatch(job);

        // Remove before any game call. A callback can reenter or reset the session.
        while (incoming.TryPeek(out var first) && (first.Result != null || Expired(first)))
        {
            incoming.Dequeue();
            if (!Expired(first)) Deliver(first, first.Result!);
            else first.Trace?.Finish("expired");
        }
    }

    private void AdvanceManual(ref Job? slot)
    {
        if (slot is not { } job) return;
        Dispatch(job);
        if (job.Result == null && !Expired(job)) return;
        slot = null;
        Deliver(job, job.Result ?? new(null, "Translation expired."));
    }

    private bool Expired(Job job) => clock.GetElapsedTime(job.Created) >= Lifetime;

    private void Collect()
    {
        for (int i = active.Count - 1; i >= 0; i--)
        {
            var job = active[i];
            var call = job.Call!;
            if (!call.Work.IsCompleted)
            {
                // Release the display position even if a translator ignores cancellation.
                // Count the actual call against capacity until it really stops.
                if (!call.Cancelled && (Expired(job) || clock.GetElapsedTime(call.Started) >= RequestTimeout))
                {
                    call.Cancel();
                    job.Result = new(null, TranslationFailure.Timeout);
                    job.Trace?.Ready(null, null, null);
                }
                continue;
            }

            active.RemoveAt(i);
            job.Call = null;
            call.Dispose();
            if (call.Cancelled) continue;

            var result = call.Work.GetAwaiter().GetResult();
            if (job.Trace != null) job.Trace.Attempts[^1].Failure = result.Error;
            if (result.RateLimit is { } retry)
            {
                backoff.Limit(retry);
                // Only retry automatic reads, and only within the original lifetime.
                if (job.Automatic && job.Retries < MaxIncomingRetries &&
                    backoff.Remaining < Lifetime - clock.GetElapsedTime(job.Created))
                {
                    if (job.Trace != null) job.Trace.Attempts[^1].Retried = true;
                    job.Retries++;
                    continue;
                }
            }
            else if (result.Text != null) backoff.Success();

            if (result.Error != null) job.Trace?.Ready(null, null, null);
            if (Expired(job)) continue;
            job.Result = result;
            if (result.Error == null)
            {
                job.Result = Checked(job, result.Text, "api");
                if (job.Result.Error == null) memory.Store(job.Key, result.Text!);
            }
            // A manual PF read can still show terms from the original. Discard
            // partial/invalid provider output and never cache the fallback.
            if (job.Channel == ChatChannel.PartyFinder &&
                (result.OutputLimit || job.Result.Error == "Numbers or roles changed.") &&
                PartyFinderReading.Read(Book, job.Request) is { } reading)
            {
                job.Trace?.Ready("pf_terms", result.Text, result.OutputLimit ? null : job.Result.Error, reading);
                job.Result = new(reading, null);
            }
        }
    }

    private void Dispatch(Job job)
    {
        if (job.Result != null || job.Call != null || Expired(job)) return;
        if ((job.Local ?? memory.Find(job.Key)) is string reused)
        {
            job.Result = Checked(job, reused, job.Local != null ? "local_dictionary" : "session_cache");
            return;
        }

        var remaining = backoff.Remaining;
        if (remaining > TimeSpan.Zero)
        {
            // A long Retry-After must not strand ready lines or cause an early retry.
            if (remaining >= Lifetime - clock.GetElapsedTime(job.Created))
            {
                job.Result = new(null, TranslationFailure.RateLimit);
                job.Trace?.Ready(null, null, null);
            }
            else job.Trace?.Waiting();
            return;
        }

        int count = 0;
        foreach (var other in active)
        {
            if (other.Request.Direction != job.Request.Direction) continue;
            // Let an identical in-flight cache key finish first. Its validated
            // result can be reused without sharing the speaker or log kind.
            if (!other.Call!.Cancelled && other.Key == job.Key) return;
            count++;
        }
        int limit = job.Request.Direction == Direction.Outgoing ? 1 : MaxConcurrentIncoming;
        if (count >= limit) return;
        job.Call = new(translator, job.Request, clock.GetTimestamp(), job.Trace?.Start());
        active.Add(job);
    }

    private static TranslationResult Checked(Job job, string? text, string source)
    {
        var candidate = text;
        string? error;
        if (job.Request.Direction == Direction.Incoming)
        {
            error = TranslationChecks.CheckLocal(job.Request.Text, text, job.Channel, job.Request.TargetLanguage,
                out var display, job.Request.ProtectedSource != null,
                job.Local == null && job.Request.SourceLanguage == "Japanese");
            if (error == null) text = display;
        }
        else error = ValidateOutgoing(job, text);
        job.Trace?.Ready(source, candidate, error, text == candidate ? null : text);
        return error != null ? new(null, error) : new(text, null);
    }

    private static string? ValidateOutgoing(Job job, string? result)
    {
        if (result == null || !ChatText.IsSafeOutgoing(result))
            return "Unsafe, empty or oversized translation.";
        if (job.Request.TargetLanguage.Equals("Japanese", StringComparison.OrdinalIgnoreCase) &&
            !ChatText.ContainsJapanese(result))
            return "No Japanese script in the translation.";
        // A short callout should never expand into a paragraph of invented instructions.
        int length = job.Request.Text.Trim().Length;
        if (length <= 12 && result.Trim().Length > 24 + 6 * length)
            return "Translation is unusually long for this message.";
        if (!RaidLanguage.PreservesOutgoing(job.Request.Text, result, job.Request.TargetLanguage))
            return "Numbers or roles changed.";
        return null;
    }

    private void Deliver(Job job, TranslationResult outcome)
    {
        var incomingJob = job.Request.Direction == Direction.Incoming;
        var expired = Expired(job);
        if (expired) job.Trace?.Finish("expired");
        if (expired && incomingJob && job.Channel != ChatChannel.PartyFinder) return;
        var result = outcome.Text;
        var reason = expired ? "Translation expired." : outcome.Error;
        if (reason != null || result == null)
        {
            job.Trace?.Finish(job.Trace.ValidationError != null ? "rejected" : "failed", reason);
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

        if (incomingJob)
        {
            var line = new LocalTranslation(job.Channel, job.Speaker!, job.Request.Text, result, job.LogKind);
            if (chat is IVerifiedChatPort adapter)
            {
                if (!adapter.TryShowLocal(line))
                {
                    job.Trace?.Finish("cancelled", "session_ended");
                    return;
                }
            }
            else chat.ShowLocal(line);
            job.Trace?.Finish("displayed");
            return;
        }
        try
        {
            if (chat is IVerifiedChatPort adapter)
            {
                if (!adapter.TrySendExplicit(job.Channel, result))
                {
                    job.Trace?.Finish("cancelled", "destination_changed");
                    return;
                }
            }
            else chat.SendExplicit(job.Channel, result);
            job.Trace?.Finish("submitted");
        }
        catch (Exception)
        {
            job.Trace?.Finish("submission_uncertain");
            chat.ShowError("Chat submission failed or is uncertain. Check chat. No retry.");
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (recorder != null) EndTraces("cancelled");
        foreach (var job in active) job.Call!.Cancel();
        active.Clear();
        incoming.Clear();
        recent.Clear();
        memory.Clear();
        outgoing = listing = null;
    }
}

namespace TLPlus.Core;

// Framework-thread only. The engine owns a single immutable settings/model,
// character, party and location snapshot. Disposing it discards both stores.
internal sealed class SessionMemory(TimeProvider clock, TranslationSettings settings)
{
    private readonly Dictionary<ChatChannel, Queue<(long At, string Text, Guid Recording)>> context = [];
    private readonly Dictionary<Key, (long At, string Text)> cache = [];
    internal sealed record Key(ChatChannel Channel, Direction Direction, string Source, string Target,
        string Text, string Context, Encounter Encounter, string? Scope);

    public string[] Snapshot(ChatChannel channel, long now, Guid recording, out int excluded)
    {
        excluded = 0;
        if (!context.TryGetValue(channel, out var lines)) return [];
        Trim(lines, now);
        // A General-tab visibility check can admit an older line after a newer one.
        // Record consent by position, without changing the live snapshot or cache key.
        var snapshot = new string[lines.Count];
        int index = 0;
        foreach (var line in lines)
        {
            if (recording != line.Recording) excluded |= 1 << index;
            snapshot[index++] = line.Text;
        }
        return snapshot;
    }

    private void Trim(Queue<(long At, string Text, Guid Recording)> lines, long now)
    {
        while (lines.TryPeek(out var line) && clock.GetElapsedTime(line.At, now).TotalMinutes >= 2)
            lines.Dequeue();
    }

    public void Prune(long now)
    {
        foreach (var lines in context.Values) Trim(lines, now);
        foreach (var (key, entry) in cache)
            if (clock.GetElapsedTime(entry.At, now).TotalSeconds >= 60)
                cache.Remove(key);
    }

    public void RememberIncoming(ChatChannel channel, string text, long now, Guid recording)
    {
        // Broader input coverage does not broaden the user's context permission.
        if (!channel.CanSend() || (channel != ChatChannel.Party && !settings.AdditionalContext)) return;
        if (!context.TryGetValue(channel, out var lines)) context[channel] = lines = new();
        if (lines.Count == 6) lines.Dequeue();
        lines.Enqueue((now, text, recording));
    }

    // ChatText rejects newlines, so this preserves exact message boundaries.
    internal static Key CacheKey(ChatChannel channel, TranslationRequest request) =>
        new(channel, request.Direction, request.SourceLanguage, request.TargetLanguage,
            request.Text, string.Join('\n', request.Context), request.Selection?.Encounter ?? Encounter.Any, request.Selection?.Scope);

    public string? Find(Key key)
    {
        if (!cache.TryGetValue(key, out var entry)) return null;
        if (clock.GetElapsedTime(entry.At).TotalSeconds < 60) return entry.Text;
        cache.Remove(key);
        return null;
    }

    public void Store(Key key, string result)
    {
        if (cache.Count >= 64) cache.Remove(cache.MinBy(pair => pair.Value.At).Key);
        cache[key] = (clock.GetTimestamp(), result);
    }

    public void Clear()
    {
        context.Clear();
        cache.Clear();
    }
}

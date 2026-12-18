namespace TLPlus.Core;

// Framework-thread only. The engine owns a single immutable settings/model,
// character, party and location snapshot. Disposing it discards both stores.
internal sealed class SessionMemory(TimeProvider clock, TranslationSettings settings)
{
    private readonly Dictionary<ChatChannel, Queue<(long At, string Text)>> context = [];
    private readonly Dictionary<Key, (long At, string Text)> cache = [];
    private sealed record Key(ChatChannel Channel, Direction Direction, string Source, string Target,
        string Text, string Context);

    public string[] Snapshot(ChatChannel channel, long now)
    {
        if (!context.TryGetValue(channel, out var lines)) return [];
        Trim(lines, now);
        return lines.Select(line => line.Text).ToArray();
    }

    private void Trim(Queue<(long At, string Text)> lines, long now)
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

    public void RememberIncoming(ChatChannel channel, string text, long now)
    {
        // Broader input coverage does not broaden the user's context permission.
        if (!channel.CanSend() || (channel != ChatChannel.Party && !settings.AdditionalContext)) return;
        if (!context.TryGetValue(channel, out var lines)) context[channel] = lines = new();
        if (lines.Count == 6) lines.Dequeue();
        lines.Enqueue((now, text));
    }

    // ChatText rejects newlines, so this preserves exact message boundaries.
    private static Key CacheKey(ChatChannel channel, TranslationRequest request) =>
        new(channel, request.Direction, request.SourceLanguage, request.TargetLanguage,
            request.Text, string.Join('\n', request.Context));

    public string? Find(ChatChannel channel, TranslationRequest request)
    {
        var key = CacheKey(channel, request);
        if (!cache.TryGetValue(key, out var entry)) return null;
        if (clock.GetElapsedTime(entry.At).TotalSeconds < 60) return entry.Text;
        cache.Remove(key);
        return null;
    }

    public void Store(ChatChannel channel, TranslationRequest request, string result)
    {
        if (cache.Count >= 64) cache.Remove(cache.MinBy(pair => pair.Value.At).Key);
        cache[CacheKey(channel, request)] = (clock.GetTimestamp(), result);
    }

    public void Clear()
    {
        context.Clear();
        cache.Clear();
    }
}

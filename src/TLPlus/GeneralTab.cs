using Dalamud.Game.Text;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.UI;
using TLPlus.Core;

namespace TLPlus;

// Chat events are global. Check only the first panel, on the framework thread.
// Neither panel text nor native references are retained between observations.
internal sealed class GeneralTab(Func<string?> read)
{
    private sealed record Candidate(XivChatType Kind, ChatChannel Channel, string Speaker, string Text,
        string Match, int Before, long Created, Guid Recording);

    private readonly List<Candidate> pending = [];
    private Candidate? beforePrint;
    private long nextPoll;

    internal static unsafe string? Read(IGameGui gui)
    {
        var panel = (AddonChatLogPanel*)gui.GetAddonByName("ChatLogPanel_0").Address;
        if (panel == null || panel->ChatText == null) return null;
        ref var text = ref panel->ChatText->NodeText;
        if (text.Length > 256 * 1024) return null;
        return text.AsReadOnlySeStringSpan().ExtractText();
    }

    // The panel separates messages with a bare CR. Lumina expands a soft wrap
    // to Environment.NewLine (CRLF on Windows, LF on Linux). Remove the pair
    // before filtering whitespace so its CR cannot split a message in two.
    // This normalization is only for visibility checks. Keep the chat event intact.
    private static string Compact(string text) => string.Concat(text.Where(c =>
        c == '\r' || (!char.IsWhiteSpace(c) && c is not (>= '\ue000' and <= '\uf8ff'))));

    private string[]? Lines()
    {
        try
        {
            if (read() is not { } panel) return null;
            string unwrapped = panel.Replace("\r\n", "", StringComparison.Ordinal);
            return Compact(unwrapped).Split('\r', StringSplitOptions.RemoveEmptyEntries);
        }
        catch (Exception) { return null; } // No fallback to unfiltered chat.
    }

    private static int Count(string[] lines, string body)
    {
        int matches = 0;
        foreach (var line in lines)
        {
            if (line.Contains("[TL+]", StringComparison.Ordinal) || !line.EndsWith(body, StringComparison.Ordinal))
                continue;
            int prefix = line.Length - body.Length;
            if (prefix == 0 || line[prefix - 1] is ':' or '：' or ']' or '】' or '>' or '》' or ')' or '）')
                matches++;
        }
        return matches;
    }

    public void Before(XivChatType kind, ChatChannel channel, string speaker, string text, Guid recording = default)
    {
        beforePrint = null;
        if (pending.Count >= TranslationEngine.IncomingQueueCapacity || Lines() is not { } lines) return;
        string match = Compact(text);
        beforePrint = new(kind, channel, speaker, text, match, Count(lines, match), Environment.TickCount64, recording);
    }

    public void After(XivChatType kind, string speaker, string text)
    {
        var candidate = beforePrint;
        beforePrint = null;
        if (candidate == null || candidate.Kind != kind || candidate.Speaker != speaker ||
            candidate.Text != text) return;
        pending.Add(candidate);
    }

    public void Tick(TranslationEngine engine)
    {
        var now = Environment.TickCount64;
        beforePrint = null;
        if (pending.Count == 0 || now < nextPoll) return;
        nextPoll = now + 80;
        pending.RemoveAll(line => now - line.Created >= 1500);
        if (pending.Count == 0 || Lines() is not { } lines) return;
        for (int i = 0; i < pending.Count;)
        {
            var item = pending[i];
            if (Count(lines, item.Match) <= item.Before) { i++; continue; }
            // Identical bodies from different channels/speakers cannot be attributed safely.
            bool ambiguous = pending.Any(other => other.Match == item.Match &&
                (other.Kind != item.Kind || other.Speaker != item.Speaker));
            pending.RemoveAll(other => other.Match == item.Match);
            if (!ambiguous) engine.Incoming(item.Channel, item.Speaker, item.Text, (ushort)item.Kind, item.Recording);
            i = 0;
        }
    }

    public void Clear()
    {
        beforePrint = null;
        pending.Clear();
        nextPoll = 0;
    }
}

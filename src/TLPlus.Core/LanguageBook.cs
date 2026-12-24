using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TLPlus.Core;

internal sealed record MatchDetail(int Start, int Length, string Text, LanguageRule Rule, string Reason);
internal sealed record Selection(string[] Hints, ulong PrivateHints, Encounter Encounter,
    string? Local = null, Origin? LocalOrigin = null);

internal sealed partial class LanguageBook
{
    internal static readonly LanguageBook Default = new(LanguageDefaults.All.Values);
    internal readonly LanguageRule[] Rules;
    private sealed record Key(string Text, LanguageRule Rule, string Hint, int Cost);
    private readonly Dictionary<string, List<Key>> terms = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<char, List<int>> lengths = [];
    private readonly Dictionary<string, List<LanguageRule>> exact = new(StringComparer.Ordinal);
    private readonly LanguageRule? food;
    private readonly record struct Hit(int Start, Key Key);

    public LanguageBook(IEnumerable<LanguageRule> definitions)
    {
        Rules = definitions.ToArray();
        if (Rules.Length > 10240) throw new InvalidDataException("Too many entries.");
        HashSet<(string, Encounter, ChatChannel?, RuleKind)> active = [];
        HashSet<string> ids = [];
        foreach (var r in Rules)
        {
            if (!ids.Add(r.Id)) throw new InvalidDataException("Duplicate entry ID.");
            if (r.Error() is { } error) throw new InvalidDataException(error);
            if (!r.Enabled) continue;
            if (r.Kind == RuleKind.Food) { food = r; continue; }
            var aliases = r.Aliases();
            foreach (var key in aliases)
            {
                if (!active.Add(r.Identity(key)))
                    throw new InvalidDataException("Duplicate source in this scope. Edit the existing entry or change the scope.");
                if (r.Local)
                {
                    if (!exact.TryGetValue(key, out var rows)) exact[key] = rows = [];
                    rows.Add(r);
                }
                else
                {
                    char first = char.ToUpperInvariant(key[0]);
                    if (!lengths.TryGetValue(first, out var sizes)) lengths[first] = sizes = [];
                    if (!sizes.Contains(key.Length)) sizes.Add(key.Length);
                    if (!terms.TryGetValue(key, out var bucket)) terms[key] = bucket = [];
                    // Only send the alias which actually matched. Include the primary
                    // term for bilingual reference, never invent a different role label.
                    string label = key == aliases[0] || r.Id is "healer-slot" or "dps-slot"
                        ? key : $"{key} / {aliases[0]}";
                    string hint = $"{label} = {r.Meaning}";
                    int cost = r.Origin == Origin.BuiltIn ? 0 : JsonSerializer.SerializeToUtf8Bytes(hint).Length + 1;
                    bucket.Add(new(key, r, hint, cost));
                }
            }
        }
    }

    private static bool Boundary(string s, int at) =>
        (uint)at >= (uint)s.Length || !char.IsAsciiLetterOrDigit(s[at]);
    private static bool Kana(string s, int at) => (uint)at < (uint)s.Length && s[at] is >= 'ァ' and <= 'ヺ' or 'ー';
    private static bool Han(string s, int at) => (uint)at < (uint)s.Length && s[at] is >= '一' and <= '鿿' or '々';

    private static bool Boundaries(string s, int start, string key) =>
        (!char.IsAsciiLetterOrDigit(key[0]) || Boundary(s, start - 1)) &&
        (!char.IsAsciiLetterOrDigit(key[^1]) || Boundary(s, start + key.Length));

    // Preserve the pre-editor history triggers independently of new terms and player edits.
    // This is built from shipped definitions only. New concepts must opt in explicitly.
    private static readonly HashSet<string> HistoryKeys = new(
        LanguageDefaults.OriginalTerms
            .Where(r => r.Id is not ("one-run" or "payment" or "clear" or "either-melee"))
            .SelectMany(r => r.Aliases()).Except(["main tank", "off tank"]).Append("clear"),
        StringComparer.OrdinalIgnoreCase);

    internal static bool NeedsHistory(string text, string source)
    {
        if (JapaneseChat.NeedsContext(source, text, false)) return true;
        if (JapaneseChat.Greeting().IsMatch(text.Trim())) return false;
        var triggers = HistoryKeys.GetAlternateLookup<ReadOnlySpan<char>>();
        for (int i = 0; i < text.Length; i++)
            if (Default.lengths.TryGetValue(char.ToUpperInvariant(text[i]), out var sizes))
                foreach (int len in sizes)
                    if (i + len <= text.Length && triggers.TryGetValue(text.AsSpan(i, len), out var key) &&
                        (!char.IsAscii(key[0]) || Boundaries(text, i, key))) return true;
        return false;
    }

    [GeneratedRegex(@"(?<![a-zA-Z0-9])(TEA|FRU|DSR|TOP|UCoB|UWU)(?![a-zA-Z0-9])|絶アレキ(?:サンダー)?(?![ァ-ヺー])|絶エデン|絶もうひとつの未来|絶竜詩|絶オメガ|絶バハ|絶アルテマ")]
    private static partial Regex Title();
    [GeneratedRegex(@"(?<![a-zA-Z0-9])(?:P3|1211)(?![a-zA-Z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TeaCode();
    [GeneratedRegex(@"(?<![A-Za-z0-9])P3(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ThirdPhase();
    [GeneratedRegex(@"未来観測(?:α|β|アルファ|ベータ)")]
    private static partial Regex Calibration();
    [GeneratedRegex(@"(?<![a-zA-Z])(?:D[1-4]|H[12]|MT|ST)\s*(?:は|も)?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RoleBeforeOffer();

    private static Encounter Named(string s)
    {
        var found = Encounter.Any;
        foreach (Match m in Title().Matches(s))
        {
            var duty = m.Value switch
            {
                "絶アレキ" or "絶アレキサンダー" => Encounter.TEA,
                "絶エデン" or "絶もうひとつの未来" => Encounter.FRU,
                "絶竜詩" => Encounter.DSR, "絶オメガ" => Encounter.TOP,
                "絶バハ" => Encounter.UCoB, "絶アルテマ" => Encounter.UWU,
                _ => Enum.Parse<Encounter>(m.Value)
            };
            if (found != Encounter.Any && found != duty) return (Encounter)(-1);
            found = duty;
        }
        return found;
    }

    internal static Encounter Detect(string text, IReadOnlyList<string> history, Encounter duty)
    {
        var name = Named(text);
        if ((int)name < 0 || name != Encounter.Any && duty != Encounter.Any && name != duty) return Encounter.Any;
        if (name != Encounter.Any) return name;
        bool jagd = text.Contains("ヤ無視") || text.Contains("ヤークト無視") || text.Contains("ヤクト無視");
        bool tea = (text.Contains("ナイサイ") && text.Contains("時間停止")) ||
            (text.Contains("ヒラ先") && TeaCode().IsMatch(text) &&
                (jagd || text.Contains("停止") && text.Contains("断絶"))) ||
            (ThirdPhase().IsMatch(text) && (text.Contains("時空潜航") ||
                text.Contains("断絶") && (text.Contains("飯RC", StringComparison.OrdinalIgnoreCase) || jagd))) ||
            (Calibration().IsMatch(text) && (text.Contains("P4", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("大審判") || text.Contains("練習") || text.Contains("クリア")));
        bool fru = text.Contains("光と闇の竜詩") ||
            (text.Contains("竜詩") && text.Contains("結晶") && (text.Contains("から") || text.Contains("まで"))) ||
            (text.Contains("時間結晶") && (text.Contains("P4") || text.Contains("45ぬけ") || text.Contains("光の暴走")));
        if (tea && fru || tea && duty is not (Encounter.Any or Encounter.TEA) ||
            fru && duty is not (Encounter.Any or Encounter.FRU)) return Encounter.Any;
        if (duty != Encounter.Any) return duty;
        if (tea) return Encounter.TEA;
        if (fru) return Encounter.FRU;
        var phase = text.Contains("P3", StringComparison.OrdinalIgnoreCase) && TeaCode().IsMatch(text);
        bool heart = text.Contains("真心");
        for (int i = history.Count - 1; i >= 0; i--)
        {
            var recent = history[i].Normalize(NormalizationForm.FormKC);
            var prior = Named(recent);
            if (prior != Encounter.Any) return (int)prior < 0 ? Encounter.Any : prior;
            phase |= recent.Contains("P3", StringComparison.OrdinalIgnoreCase) && TeaCode().IsMatch(recent);
            heart |= recent.Contains("真心");
        }
        return phase && heart ? Encounter.TEA : Encounter.Any;
    }

    private static bool Allowed(Key k, string text, int pos, bool outage, ref bool? payment)
    {
        int end = pos + k.Text.Length;
        if (k.Text.Contains("断絶") && outage) return false;
        if (k.Text == "TEA" && !text.AsSpan(pos, 3).SequenceEqual("TEA")) return false;
        if (k.Text == "断絶" && (Han(text, pos - 1) ||
            Han(text, end) && !text.AsSpan(end).StartsWith("来") && !text.AsSpan(end).StartsWith("練習") &&
            !text.AsSpan(end).StartsWith("安定") && !text.AsSpan(end).StartsWith("目指"))) return false;
        return k.Rule.Id switch
        {
            "nisi" when k.Text == "ナイサイ" => !Kana(text, pos - 1) &&
                (!Kana(text, end) || text.AsSpan(end).StartsWith("ヒラ先")),
            "arms" or "healer" or "clumsy" or "clumsy-tank" or "supports" =>
                !Kana(text, pos - 1) && !Kana(text, end),
            "offer-role" when k.Text == "できます" => RoleBeforeOffer().IsMatch(text.AsSpan(0, pos)),
            "ordinal" => pos > 0 && char.IsAsciiDigit(text[pos - 1]),
            "food-rc" => pos > 0 && char.IsAsciiDigit(text[pos - 1]),
            "hand" => !Han(text, pos - 1),
            "tea" => !Kana(text, end),
            "payment" => payment ??= Payment.Explicit(text),
            "stasis" when k.Text == "停止" => !Han(text, pos - 1) && !Han(text, end) &&
                text.Contains("ヒラ先") && text.Contains("断絶") && TeaCode().IsMatch(text),
            "darklit" or "darklit-start" => !text.Contains("絶竜詩"),
            _ => true
        };
    }

    private LanguageRule? FindLocal(string text, ChatChannel channel, bool japanese, Encounter encounter, bool legacy)
    {
        if (!exact.TryGetValue(text, out var candidates)) return null;
        LanguageRule? best = null;
        foreach (var r in candidates)
        {
            if (legacy && r.Kind != RuleKind.Legacy || japanese != r.Japanese ||
                (r.Channel.HasValue || channel == ChatChannel.PartyFinder) && r.Channel != channel ||
                r.Encounter != Encounter.Any && r.Encounter != encounter) continue;
            if (best == null || r.Specificity > best.Specificity) best = r;
        }
        return best;
    }

    private Selection? Local(string text, ChatChannel channel, string source, string target, Encounter encounter,
        List<MatchDetail>? details)
    {
        bool japanese = target.Equals("English", StringComparison.OrdinalIgnoreCase) &&
            (source == "Japanese" || channel == ChatChannel.PartyFinder && ChatText.ContainsJapanese(text));
        if (!japanese && !(source == "English" && target.Equals("Japanese", StringComparison.OrdinalIgnoreCase))) return null;
        string whole = text.Trim();
        var row = FindLocal(whole, channel, japanese, encounter, false);
        if (row == null && japanese && channel != ChatChannel.PartyFinder)
        {
            var trimmed = whole.TrimEnd('。', '.', '!');
            if (trimmed.Length != whole.Length) row = FindLocal(trimmed, channel, true, encounter, true);
        }
        string? result = row?.Meaning;
        if (row == null && japanese && food != null && (food.Channel.HasValue || channel == ChatChannel.PartyFinder
                ? food.Channel == channel : true) && (food.Encounter == Encounter.Any || encounter == food.Encounter))
        {
            var match = JapaneseChat.FoodQuestion().Match(whole);
            if (match.Success)
            {
                row = food;
                string n = match.Groups[1].Value;
                result = (n == "1" ? row.Meaning : row.Plural!).Replace("{n}", n);
            }
        }
        if (row == null) return null;
        details?.Add(new(0, text.Length, text, row, "Local match"));
        return new([], 0, encounter, result, row.Origin);
    }

    // Caller normalizes once. Preview can request explanations without affecting live matching.
    internal Selection Select(string text, ChatChannel channel, Direction direction, string source, string target,
        IReadOnlyList<string> history, Encounter duty = Encounter.Any, List<MatchDetail>? details = null)
    {
        var encounter = Detect(text, channel == ChatChannel.PartyFinder ? [] : history, duty);
        var local = direction == Direction.Incoming ? Local(text, channel, source, target, encounter, details) : null;
        if (local != null && details == null) return local;

        bool outage = text.Contains("通信") || text.Contains("連絡") || text.Contains("回線");
        bool? payment = null;
        List<Hit>? hits = null;
        // Probe only lengths present at this starting character. Candidate spans do not
        // allocate, even with thousands of aliases sharing a prefix.
        var lookup = terms.GetAlternateLookup<ReadOnlySpan<char>>();
        for (int i = 0; i < text.Length; i++)
        {
            if (!lengths.TryGetValue(char.ToUpperInvariant(text[i]), out var sizes)) continue;
            foreach (int len in sizes)
            {
                if (i + len > text.Length || !lookup.TryGetValue(text.AsSpan(i, len), out var bucket)) continue;
                foreach (var key in bucket)
                {
                    var r = key.Rule;
                    if (r.Encounter != Encounter.Any && r.Encounter != encounter ||
                        !(Boundaries(text, i, key.Text) || r.Id == "food-rc" && key.Text == "飯RC" &&
                            i + len < text.Length && char.IsAsciiDigit(text[i + len]) &&
                            text.AsSpan(i + len + 1).StartsWith("飯")) ||
                        !Allowed(key, text, i, outage, ref payment)) continue;
                    (hits ??= []).Add(new(i, key));
                    if (hits.Count >= 4096) break;
                }
                if (hits?.Count >= 4096) break;
            }
            if (hits?.Count >= 4096) break;
        }
        if (hits == null) return local ?? new([], 0, encounter);
        hits.Sort(static (a, b) =>
        {
            int cmp = b.Key.Text.Length.CompareTo(a.Key.Text.Length);
            if (cmp == 0) cmp = b.Key.Rule.Specificity.CompareTo(a.Key.Rule.Specificity);
            if (cmp == 0) cmp = b.Key.Rule.Origin.CompareTo(a.Key.Rule.Origin);
            return cmp == 0 ? a.Start.CompareTo(b.Start) : cmp;
        });
        var occupied = new bool[text.Length];
        List<string> hints = [];
        HashSet<string> used = [];
        int remaining = 1023; // Include both JSON brackets and the final comma saved by the array.
        ulong privateHints = 0;
        foreach (var hit in hits)
        {
            var key = hit.Key;
            var r = key.Rule;
            var span = occupied.AsSpan(hit.Start, key.Text.Length);
            string reason;
            if (local != null) reason = "Skipped · local dictionary";
            else if (span.Contains(true)) reason = "Overlapping phrase";
            else
            {
                span.Fill(true);
                string identity = r.Id is "healer-slot" or "dps-slot" ? key.Text : r.Id;
                if (!used.Add(identity)) reason = "Duplicate hint";
                else if (hints.Count == 40) reason = "40 hint limit";
                else
                {
                    int bytes = key.Cost;
                    if (bytes > remaining) reason = "Custom hint budget";
                    else
                    {
                        remaining -= bytes;
                        if (bytes != 0) privateHints |= 1UL << hints.Count;
                        hints.Add(key.Hint);
                        reason = "Selected";
                    }
                }
            }
            details?.Add(new(hit.Start, key.Text.Length, text.Substring(hit.Start, key.Text.Length), r, reason));
        }
        return local ?? new(hints.ToArray(), privateHints, encounter);
    }
}

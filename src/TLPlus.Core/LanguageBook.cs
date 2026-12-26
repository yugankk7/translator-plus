using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TLPlus.Core;

internal sealed record MatchDetail(int Start, int Length, string Text, LanguageRule Rule, string Reason);
internal sealed record Selection(string[] Hints, ulong PrivateHints, Encounter Encounter,
    string? Local = null, Origin? LocalOrigin = null, string? Scope = null);

internal sealed partial class LanguageBook
{
    internal static readonly LanguageBook Default = new(LanguageDefaults.All.Values);
    internal readonly LanguageRule[] Rules;
    private sealed record Key(string Text, LanguageRule Rule, string Hint, int Cost, string Scope, bool Private, bool Distinctive);
    private readonly Dictionary<string, List<Key>> terms = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<char, List<int>> lengths = [];
    private readonly Dictionary<string, List<LanguageRule>> exact = new(StringComparer.Ordinal);
    private readonly LanguageRule? food;
    private readonly record struct Hit(int Start, Key Key);

    public LanguageBook(IEnumerable<LanguageRule> definitions, IEnumerable<Booklet>? booklets = null)
    {
        Rules = definitions.ToArray();
        if (Rules.Length > 10240 + LanguageDefaults.All.Count || Rules.Count(r => r.Origin != Origin.BuiltIn) > 10240)
            throw new InvalidDataException("Too many entries.");
        var library = new Dictionary<string, Booklet>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in booklets ?? Booklet.Defaults)
        {
            b.Validate();
            if (!library.TryAdd(b.Id, b)) throw new InvalidDataException("Duplicate booklet ID.");
        }
        if (Rules.Any(r => !r.Local && r.BookletId == null && r.BookId == Booklet.Personal.Id))
            library.TryAdd(Booklet.Personal.Id, Booklet.Personal);
        Booklets = library;
        HashSet<(string, Encounter, ChatChannel?, RuleKind)> active = [];
        HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
        foreach (var r in Rules)
        {
            if (!ids.Add(r.Id)) throw new InvalidDataException("Duplicate entry ID.");
            if (r.Error() is { } error) throw new InvalidDataException(error);
            if (r.Local && !r.Enabled) continue;
            if (r.Kind == RuleKind.Food) { food = r; continue; }
            var aliases = r.Aliases();
            if (!r.Local) IndexRule(r, aliases);
            var scope = r.Local ? "" : ScopeOf(r);
            foreach (var key in aliases)
            {
                if (r.Local && !active.Add(r.Identity(key)))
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
                    string primary = aliases[0];
                    if (r.EnglishCount is int split && split > 0 && split < aliases.Length)
                        primary = Array.IndexOf(aliases, key) < split ? aliases[split] : aliases[0];
                    string label = key == primary || r.Id is "healer-slot" or "dps-slot"
                        ? key : $"{key} / {primary}";
                    string hint = $"{label} = {r.Meaning}" + (r.Context.Length == 0 ? "" : $" ({r.Context})");
                    int cost = JsonSerializer.SerializeToUtf8Bytes(hint).Length + 1;
                    bucket.Add(new(key, r, hint, cost, scope, r.Origin != Origin.BuiltIn,
                        r.Distinctive || LanguageDefaults.DistinctiveAlias(r.Id, key)));
                }
            }
        }
        foreach (var bucket in terms.Values)
            if (bucket.Count > 1) bucket.Sort((a, b) => string.CompareOrdinal(a.Rule.Id, b.Rule.Id));
        foreach (var sizes in lengths.Values) sizes.Sort((a, b) => b.CompareTo(a));
    }

    internal string ScopeOf(LanguageRule r)
    {
        var b = Booklets[r.BookId];
        if (LanguageDefaults.All.TryGetValue(r.Id, out var original))
        {
            if (r.Encounter != original.Encounter) return r.Encounter == Encounter.Any ? "" : r.Encounter.ToString();
            // Legacy unscoped definitions (including Nisi) remain usable on their own.
            if (original.Encounter == Encounter.Any && Booklet.Factory[b.Id].Encounter != "") return "";
        }
        else if (r.Encounter != Encounter.Any) return r.Encounter.ToString();
        return GlossaryText.Normalize(b.Encounter);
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

    private static Encounter Detect(string text, IReadOnlyList<string> history, Encounter duty)
    {
        var name = Named(text);
        if ((int)name < 0 || name != Encounter.Any && duty != Encounter.Any && name != duty) return (Encounter)(-1);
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
            fru && duty is not (Encounter.Any or Encounter.FRU)) return (Encounter)(-1);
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
            "laughter" => pos > 0 && end == text.Length && ChatText.ContainsJapanese(text),
            "top" when k.Text == "TOP" => text.AsSpan(pos, 3).SequenceEqual("TOP"),
            "uwu" when k.Text == "UWU" => text.AsSpan(pos, 3).SequenceEqual("UWU"),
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

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    // An association can also be a new encounter name, outside the known duty IDs.
    // Never use booklet activation to break a contradiction in the evidence.
    private string Resolve(string text, IReadOnlyList<string> history, Encounter duty, List<Hit> hits)
    {
        var current = Detect(text, [], duty);
        if ((int)current < 0) return "";
        string scope = current == Encounter.Any ? "" : current.ToString();
        string sole = "";
        bool multiple = false;
        foreach (var b in Booklets.Values)
        {
            if (!b.Enabled || b.Encounter.Length == 0) continue;
            string name = GlossaryText.Normalize(b.Encounter);
            if (sole.Length != 0 && !Same(sole, name)) multiple = true;
            sole = name;
            if (Enum.TryParse<Encounter>(name, true, out var known) && Enum.IsDefined(known)) continue;
            if (!Mentions(text, name)) continue;
            if (scope.Length != 0 && !Same(name, scope)) return "";
            scope = name;
        }
        foreach (var hit in hits)
        {
            var k = hit.Key;
            if (k.Scope == "" || !k.Distinctive) continue;
            if (scope.Length != 0 && !Same(k.Scope, scope)) return "";
            scope = k.Scope;
        }
        if (scope != "") return scope;
        for (int i = history.Count - 1; i >= 0; i--)
        {
            string recent = history[i].Normalize(NormalizationForm.FormKC);
            var prior = Detect(recent, [], Encounter.Any);
            if ((int)prior < 0) return "";
            if (prior != Encounter.Any) return prior.ToString();
            foreach (var b in Booklets.Values)
            {
                if (!b.Enabled || b.Encounter.Length == 0 || Enum.TryParse<Encounter>(b.Encounter, true, out _) ||
                    !Mentions(recent, b.Encounter)) continue;
                if (scope.Length != 0 && !Same(scope, b.Encounter)) return "";
                scope = b.Encounter;
            }
            if (scope != "") return scope;
            // Only search for encounter cues. Never add terms from a previous message.
            var cues = FindHits(GlossaryText.Normalize(recent), null, onlyCues: true);
            if (cues == null) continue;
            foreach (var cue in cues)
            {
                if (scope != "" && !Same(scope, cue.Key.Scope)) return "";
                scope = cue.Key.Scope;
            }
            if (scope != "") return scope;
        }
        var combined = Detect(text, history, duty);
        if (combined != Encounter.Any) return combined.ToString();
        return !multiple && sole.Length > 0 && hits.Any(h => Same(h.Key.Scope, sole)) ? sole : "";
    }

    private static bool Mentions(string text, string name)
    {
        int at = 0;
        while ((at = text.IndexOf(name, at, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            if (Boundaries(text, at, name)) return true;
            at++;
        }
        return false;
    }

    private List<Hit>? FindHits(string text, List<MatchDetail>? details, bool onlyCues = false)
    {
        bool outage = text.Contains("通信") || text.Contains("連絡") || text.Contains("回線");
        bool? payment = null;
        List<Hit>? hits = null;
        var lookup = terms.GetAlternateLookup<ReadOnlySpan<char>>();
        for (int i = 0; i < text.Length; i++)
        {
            if (!lengths.TryGetValue(char.ToUpperInvariant(text[i]), out var sizes)) continue;
            foreach (int len in sizes)
            {
                if (i + len > text.Length || !lookup.TryGetValue(text.AsSpan(i, len), out var bucket)) continue;
                int earlier = hits?.Count ?? 0;
                foreach (var key in bucket)
                {
                    if (onlyCues && (!key.Distinctive || key.Scope.Length == 0)) continue;
                    var r = key.Rule;
                    if (!(Boundaries(text, i, key.Text) || r.Id == "food-rc" && key.Text == "飯RC" &&
                            i + len < text.Length && char.IsAsciiDigit(text[i + len]) &&
                            text.AsSpan(i + len + 1).StartsWith("飯"))) continue;
                    if (!r.Enabled || !Booklets[r.BookId].Enabled || !Allowed(key, text, i, outage, ref payment))
                    {
                        if (details is { Count: < 4096 })
                            details.Add(new(i, len, key.Text, r, !r.Enabled ? "Entry disabled" :
                                !Booklets[r.BookId].Enabled ? "Booklet disabled" : "Context guard"));
                        continue;
                    }
                    // Never let an incomplete bucket arbitrarily resolve a conflict.
                    if (hits?.Count == 4096)
                    {
                        hits.RemoveRange(earlier, hits.Count - earlier);
                        details?.Add(new(i, len, key.Text, r, "Match limit"));
                        return hits;
                    }
                    (hits ??= []).Add(new(i, key));
                }
                if (hits?.Count >= 4096) break;
            }
            if (hits?.Count >= 4096) break;
        }
        return hits;
    }

    internal const int HintLimit = 40, TotalBytes = 3072, PrivateBytes = 1024;

    // Local matching always uses the unmodified whole message and the existing
    // duty/history policy. Glossary-only evidence cannot enable a local translation.
    internal Selection Select(string text, ChatChannel channel, Direction direction, string source, string target,
        IReadOnlyList<string> history, Encounter duty = Encounter.Any, List<MatchDetail>? details = null,
        IReadOnlyList<string>? recent = null)
    {
        if (channel == ChatChannel.PartyFinder) history = recent = [];
        var encounter = Detect(text, history, duty);
        if ((int)encounter < 0) encounter = Encounter.Any;
        var local = direction == Direction.Incoming ? Local(text, channel, source, target, encounter, details) : null;
        if (local != null && details == null) return local;
        text = GlossaryText.Normalize(text);
        var hits = FindHits(text, details);
        if (hits == null) return local ?? new([], 0, encounter);
        string scope = hits.Any(h => h.Key.Scope.Length > 0)
            ? Resolve(text, recent ?? history, duty, hits) : encounter == Encounter.Any ? "" : encounter.ToString();
        if (!Enum.TryParse(scope, true, out encounter) || !Enum.IsDefined(encounter)) encounter = Encounter.Any;
        hits.Sort(static (a, b) =>
        {
            int cmp = b.Key.Text.Length.CompareTo(a.Key.Text.Length);
            if (cmp == 0) cmp = a.Start.CompareTo(b.Start);
            if (cmp == 0) cmp = (a.Key.Scope == "").CompareTo(b.Key.Scope == "");
            if (cmp == 0) cmp = b.Key.Rule.Origin.CompareTo(a.Key.Rule.Origin);
            if (cmp == 0) cmp = string.CompareOrdinal(a.Key.Hint, b.Key.Hint);
            return cmp == 0 ? string.CompareOrdinal(a.Key.Rule.Id, b.Key.Rule.Id) : cmp;
        });

        var occupied = new bool[text.Length];
        List<string> hints = [];
        HashSet<string> used = [];
        int remaining = TotalBytes - 1, custom = PrivateBytes - 1;
        ulong privateHints = 0;
        // Group equal spans. Equally ranked incompatible readings are withheld
        // together rather than choosing a winner by insertion order.
        for (int i = 0; i < hits.Count;)
        {
            var hit = hits[i];
            int end = i + 1;
            while (end < hits.Count && hits[end].Start == hit.Start && hits[end].Key.Text.Length == hit.Key.Text.Length) end++;
            var span = occupied.AsSpan(hit.Start, hit.Key.Text.Length);
            Key? winner = null;
            bool conflict = false;
            for (int j = i; j < end; j++)
            {
                var k = hits[j].Key;
                if (k.Scope != "" && !Same(k.Scope, scope)) continue;
                if (winner == null) winner = k;
                else if (Same(winner.Scope, k.Scope) && winner.Rule.Origin == k.Rule.Origin &&
                    (!Same(winner.Rule.Meaning, k.Rule.Meaning) || !Same(winner.Rule.Context, k.Rule.Context))) conflict = true;
            }
            bool overlaps = span.Contains(true);
            if (winner != null) span.Fill(true);
            for (; i < end; i++)
            {
                var key = hits[i].Key;
                var r = key.Rule;
                string reason;
                if (local != null) reason = "Skipped · local dictionary";
                else if (key.Scope != "" && !Same(key.Scope, scope))
                    reason = scope == "" ? "Ambiguous encounter" : "Different encounter";
                else if (overlaps) reason = "Overlapping phrase";
                else if (conflict) reason = "Ambiguous meanings";
                else if (key != winner) reason = "Overlapping definition";
                else if (!used.Add(r.Id is "healer-slot" or "dps-slot" ? key.Text : r.Id)) reason = "Duplicate hint";
                else if (hints.Count == HintLimit) reason = "40 hint limit";
                else if (key.Private && key.Cost > custom) reason = "Custom hint budget";
                else if (key.Cost > remaining) reason = "Total hint budget";
                else
                {
                    remaining -= key.Cost;
                    if (key.Private)
                    {
                        custom -= key.Cost;
                        privateHints |= 1UL << hints.Count;
                    }
                    hints.Add(key.Hint);
                    reason = "Selected";
                }
                details?.Add(new(hit.Start, key.Text.Length, text.Substring(hit.Start, key.Text.Length), r, reason));
            }
        }
        return local ?? new(hints.ToArray(), privateHints, encounter, Scope: scope);
    }
}

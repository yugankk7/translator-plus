using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TLPlus.Core;

internal enum Encounter { Any, TEA, FRU, DSR, TOP, UCoB, UWU }
internal enum RuleKind { Term, Japanese, English, Legacy, Food }
internal enum Origin { BuiltIn, Modified, Custom }

internal sealed record LanguageRule(string Id, string Keys, string Meaning, Encounter Encounter = Encounter.Any,
    ChatChannel? Channel = null, RuleKind Kind = RuleKind.Term, bool Enabled = true, string? Plural = null)
{
    internal bool Local => Kind != RuleKind.Term;
    internal Origin Origin => !LanguageDefaults.All.TryGetValue(Id, out var original) ? Origin.Custom :
        this == original ? Origin.BuiltIn : Origin.Modified;
    internal string[] Aliases() => Keys.Normalize(NormalizationForm.FormKC).Split('|', StringSplitOptions.TrimEntries);
    internal int Specificity => (Encounter != Encounter.Any ? 2 : 0) + (Channel != null ? 1 : 0);
    internal bool Japanese => Kind != RuleKind.English;
    internal (string, Encounter, ChatChannel?, RuleKind) Identity(string alias) =>
        (Local ? alias : alias.ToUpperInvariant(), Encounter, Channel, Kind == RuleKind.Legacy ? RuleKind.Japanese : Kind);

    private static bool Plain(string text, int limit) => text != null && text.Length <= limit &&
        ChatText.IsSafeLocal(text) && !text.Normalize(NormalizationForm.FormKC).TrimStart().StartsWith('/');

    internal string? Error()
    {
        if (!Enum.IsDefined(Kind) || !Enum.IsDefined(Encounter) ||
            (Channel.HasValue && (!Enum.IsDefined(Channel.Value) || !Local)))
            return "Choose a valid scope.";
        if (!Plain(Keys, Local ? 1500 : 520) || !Plain(Meaning, Local ? 1500 : 160))
            return "Enter safe, single-line text. Meanings allow 160 characters, translations up to 1,500.";
        if (Kind == RuleKind.Food)
        {
            if (Plural == null || !Plain(Plural, 1500)) return "Enter both count templates.";
            for (int i = 1; i <= 9; i++)
            {
                var template = i == 1 ? Meaning : Plural;
                if (template.Split("{n}").Length != 2 ||
                    TranslationChecks.CheckLocal($"もう{i}飯いけますか?", template.Replace("{n}", i.ToString()),
                        ChatChannel.Party, "English", out _) != null)
                    return "Keep one {n} count in each template.";
            }
            return null;
        }
        var keys = Aliases();
        if (keys.Length > 8 || keys.Distinct(Local ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase).Count() != keys.Length)
            return "Provide up to eight distinct source forms.";
        foreach (var key in keys)
        {
            if (!Plain(key, Local ? 1000 : 64)) return "Invalid source. Terms allow 64 characters and messages 1,000.";
            if (Local && TranslationChecks.CheckLocal(key, Meaning, Channel ?? ChatChannel.Party,
                    Japanese ? "English" : "Japanese", out _) is string error) return error;
        }
        return null;
    }
}

// Config contains no compiled indexes or complete built-in copies. A null field
// inherits the next shipped default. Channel -1 explicitly clears a restriction.
internal static class LanguageStorage
{
    private sealed record Change(string Id, string? Keys, string? Meaning, Encounter? Encounter,
        int? Channel, RuleKind? Kind, bool? Enabled, string? Plural);
    private sealed record Data(int Version, Change[] Changes);
    private static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 8
    };

    internal static string? Save(LanguageBook book)
    {
        List<Change> changes = [];
        foreach (var r in book.Rules)
        {
            LanguageDefaults.All.TryGetValue(r.Id, out var old);
            if (old == r) continue;
            changes.Add(new(r.Id, old?.Keys == r.Keys ? null : r.Keys,
                old?.Meaning == r.Meaning ? null : r.Meaning,
                old?.Encounter == r.Encounter ? null : r.Encounter,
                old?.Channel == r.Channel ? null : (int?)r.Channel ?? -1,
                old == null ? r.Kind : null, old?.Enabled == r.Enabled ? null : r.Enabled,
                old?.Plural == r.Plural ? null : r.Plural));
        }
        if (changes.Count == 0) return null;
        string json = JsonSerializer.Serialize(new Data(1, changes.ToArray()), Options);
        if (json.Length > 8_388_608) throw new InvalidDataException("Language settings are too large.");
        return json;
    }

    internal static LanguageBook Load(string? json, out string? warning)
    {
        warning = null;
        if (json == null) return LanguageBook.Default;
        try
        {
            if (json.Length > 8_388_608) throw new InvalidDataException();
            var data = JsonSerializer.Deserialize<Data>(json, Options);
            if (data is not { Version: 1, Changes.Length: <= 10240 }) throw new InvalidDataException();
            var rules = new Dictionary<string, LanguageRule>(LanguageDefaults.All);
            HashSet<string> seen = [];
            foreach (var c in data.Changes)
            {
                if (c == null || string.IsNullOrEmpty(c.Id) || !seen.Add(c.Id)) throw new InvalidDataException();
                if (rules.TryGetValue(c.Id, out var original))
                {
                    if (c.Kind != null || original.Kind == RuleKind.Food && c.Keys != null)
                        throw new InvalidDataException();
                }
                else
                {
                    if (!Guid.TryParseExact(c.Id, "N", out _) ||
                        c.Kind is not (RuleKind.Term or RuleKind.Japanese or RuleKind.English))
                        throw new InvalidDataException();
                    original = new(c.Id, "", "", Kind: c.Kind.Value);
                }
                rules[c.Id] = original with
                {
                    Keys = c.Keys ?? original.Keys, Meaning = c.Meaning ?? original.Meaning,
                    Encounter = c.Encounter ?? original.Encounter,
                    Channel = c.Channel switch { null => original.Channel, -1 => null, _ => (ChatChannel)c.Channel.Value },
                    Enabled = c.Enabled ?? original.Enabled, Plural = c.Plural ?? original.Plural
                };
            }
            // An existing player alias can become a shipped default on upgrade.
            // Resolve only inherited forms. Conflicts between explicit edits
            // still fail validation, as do duplicate entries added in the editor.
            var explicitForms = data.Changes.Where(c => c.Keys != null).Select(c => c.Id).ToHashSet();
            var scoped = data.Changes.Where(c => c.Keys == null && (c.Encounter != null || c.Channel != null))
                .Select(c => c.Id).ToHashSet();
            HashSet<(string, Encounter, ChatChannel?, RuleKind)> reserved = [];
            HashSet<(string, Encounter, ChatChannel?, RuleKind)> scopedForms = [];
            foreach (var id in explicitForms.Concat(scoped))
            {
                var row = rules[id];
                if (!row.Enabled || row.Kind == RuleKind.Food) continue;
                if (row.Keys.Length > (row.Local ? 1500 : 520)) throw new InvalidDataException();
                var target = explicitForms.Contains(id) ? reserved : scopedForms;
                foreach (var alias in row.Aliases()) target.Add(row.Identity(alias));
            }
            if (reserved.Count > 0 || scopedForms.Count > 0)
            {
                foreach (var id in LanguageDefaults.All.Keys)
                {
                    var row = rules[id];
                    if (!row.Enabled || explicitForms.Contains(id) || row.Kind == RuleKind.Food) continue;
                    var keys = row.Aliases();
                    // Changing the encounter alone still inherits future aliases.
                    var available = keys.Where(k => !reserved.Contains(row.Identity(k)) &&
                        (scoped.Contains(id) || !scopedForms.Contains(row.Identity(k)))).ToArray();
                    if (available.Length == keys.Length) continue;
                    rules[id] = available.Length == 0 ? row with { Enabled = false }
                        : row with { Keys = string.Join('|', available) };
                }
            }
            return new LanguageBook(rules.Values);
        }
        catch (Exception e) when (e is JsonException or InvalidDataException or ArgumentException)
        {
            warning = "Language settings need review. Defaults are active. The saved data is preserved until you reset it.";
            return LanguageBook.Default;
        }
    }
}

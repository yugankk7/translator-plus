using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TLPlus.Core;

internal enum Encounter { Any, TEA, FRU, DSR, TOP, UCoB, UWU }
internal enum RuleKind { Term, Japanese, English, Legacy, Food }
internal enum Origin { BuiltIn, Modified, Custom }

internal sealed record LanguageRule(string Id, string Keys, string Meaning, Encounter Encounter = Encounter.Any,
    ChatChannel? Channel = null, RuleKind Kind = RuleKind.Term, bool Enabled = true, string? Plural = null,
    string? BookletId = null, string Context = "", int? EnglishCount = null, bool Distinctive = false)
{
    internal bool Local => Kind != RuleKind.Term;
    internal Origin Origin => !LanguageDefaults.All.TryGetValue(Id, out var original) ? Origin.Custom :
        this == original ? Origin.BuiltIn : Origin.Modified;
    internal string BookId => BookletId ?? LanguageDefaults.Owner(Id);
    internal string[] Aliases()
    {
        var forms = Keys.Normalize(NormalizationForm.FormKC).Split('|', StringSplitOptions.TrimEntries);
        if (!Local)
            for (int i = 0; i < forms.Length; i++) forms[i] = GlossaryText.Normalize(forms[i]);
        return forms;
    }

    // Old rules mix scripts in display order. Explicitly edited forms have an
    // English prefix so even a Japanese abbreviation in Latin letters round trips.
    internal (string[] English, string[] Japanese) Forms()
    {
        var keys = Aliases();
        static bool IsJapanese(string key) => key.Contains('〆') || ChatText.ContainsJapanese(key);
        return EnglishCount is int n ? (keys[..n], keys[n..]) :
            (keys.Where(k => !IsJapanese(k)).ToArray(), keys.Where(IsJapanese).ToArray());
    }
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
        if (Local && (Distinctive || BookletId != null || Context != "" || EnglishCount != null) ||
            !Local && (Context != "" && !Plain(Context, 240) || Plural != null))
            return "Context must be safe, single-line text up to 240 characters.";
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
        if (EnglishCount < 0 || EnglishCount > keys.Length || keys.Length > 8 || keys.Distinct(Local ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase).Count() != keys.Length)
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
        int? Channel, RuleKind? Kind, bool? Enabled, string? Plural,
        string? BookletId, string? Context, int? EnglishCount, bool? Distinctive);
    private sealed record Data(int Version, Change[] Changes, Booklet[]? Booklets, string[]? Disabled);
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
                old?.Plural == r.Plural ? null : r.Plural, r.BookletId,
                (old?.Context ?? "") == r.Context ? null : r.Context, r.EnglishCount, r.Distinctive == (old?.Distinctive ?? false) ? null : r.Distinctive));
        }
        var metadata = book.Booklets.Values.Select(b => b with { Enabled = true })
            .Where(b => !Booklet.Factory.TryGetValue(b.Id, out var original) || original != b)
            .OrderBy(b => b.Id, StringComparer.Ordinal).ToArray();
        var disabled = book.Booklets.Values.Where(b => !b.Enabled).Select(b => b.Id).Order(StringComparer.Ordinal).ToArray();
        if (changes.Count == 0 && metadata.Length == 0 && disabled.Length == 0) return null;
        string json = JsonSerializer.Serialize(new Data(2, changes.ToArray(), metadata, disabled), Options);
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
            if (data is not { Version: 1 or 2, Changes.Length: <= 10240 }) throw new InvalidDataException();
            var books = new Dictionary<string, Booklet>(Booklet.Factory);
            if (data.Version == 2)
            {
                if (data.Booklets == null || data.Disabled == null) throw new InvalidDataException();
                HashSet<string> ids = [];
                foreach (var b in data.Booklets)
                {
                    if (b == null || string.IsNullOrEmpty(b.Id) || !ids.Add(b.Id)) throw new InvalidDataException();
                    books[b.Id] = b;
                }
                foreach (var id in data.Disabled)
                {
                    if (!books.TryGetValue(id, out var b) || !b.Enabled) throw new InvalidDataException();
                    books[id] = b with { Enabled = false };
                }
            }
            var rules = new Dictionary<string, LanguageRule>(LanguageDefaults.All);
            HashSet<string> seen = [];
            foreach (var c in data.Changes)
            {
                if (c == null || string.IsNullOrEmpty(c.Id) || !seen.Add(c.Id)) throw new InvalidDataException();
                if (rules.TryGetValue(c.Id, out var original))
                {
                    if (c.Kind != null || c.BookletId != null || original.Kind == RuleKind.Food && c.Keys != null)
                        throw new InvalidDataException();
                }
                else
                {
                    if (!Guid.TryParseExact(c.Id, "N", out _) ||
                        c.Kind is not (RuleKind.Term or RuleKind.Japanese or RuleKind.English))
                        throw new InvalidDataException();
                    original = new(c.Id, "", "", Kind: c.Kind.Value);
                }
                string keys = c.Keys ?? original.Keys;
                if (data.Version == 1 && !original.Local && c.Keys != null && keys.Length <= 520)
                {
                    var forms = (original with { Keys = keys }).Aliases();
                    var distinct = forms.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    if (distinct.Length != forms.Length) keys = string.Join('|', distinct);
                }
                rules[c.Id] = original with
                {
                    Keys = keys, Meaning = c.Meaning ?? original.Meaning,
                    Encounter = c.Encounter ?? original.Encounter,
                    Channel = c.Channel switch { null => original.Channel, -1 => null, _ => (ChatChannel)c.Channel.Value },
                    Enabled = c.Enabled ?? original.Enabled, Plural = c.Plural ?? original.Plural,
                    BookletId = c.BookletId, Context = c.Context ?? original.Context, EnglishCount = c.EnglishCount,
                    Distinctive = c.Distinctive ?? original.Distinctive
                };
            }
            // Only exact dictionary translations require unique sources.
            // Glossary collisions are resolved at match time, never by deleting aliases.
            var explicitForms = data.Changes.Where(c => c.Keys != null).Select(c => c.Id).ToHashSet();
            var scoped = data.Changes.Where(c => c.Keys == null && (c.Encounter != null || c.Channel != null))
                .Select(c => c.Id).ToHashSet();
            HashSet<(string, Encounter, ChatChannel?, RuleKind)> reserved = [];
            HashSet<(string, Encounter, ChatChannel?, RuleKind)> scopedForms = [];
            foreach (var id in explicitForms.Concat(scoped))
            {
                var row = rules[id];
                if (!row.Local || !row.Enabled || row.Kind == RuleKind.Food) continue;
                if (row.Keys.Length > (row.Local ? 1500 : 520)) throw new InvalidDataException();
                var target = explicitForms.Contains(id) ? reserved : scopedForms;
                foreach (var alias in row.Aliases()) target.Add(row.Identity(alias));
            }
            if (reserved.Count > 0 || scopedForms.Count > 0)
            {
                foreach (var id in LanguageDefaults.All.Keys)
                {
                    var row = rules[id];
                    if (!row.Local || !row.Enabled || explicitForms.Contains(id) || row.Kind == RuleKind.Food) continue;
                    var keys = row.Aliases();
                    // Changing the encounter alone still inherits future aliases.
                    var available = keys.Where(k => !reserved.Contains(row.Identity(k)) &&
                        (scoped.Contains(id) || !scopedForms.Contains(row.Identity(k)))).ToArray();
                    if (available.Length == keys.Length) continue;
                    rules[id] = available.Length == 0 ? row with { Enabled = false }
                        : row with { Keys = string.Join('|', available) };
                }
            }
            return new LanguageBook(rules.Values, books.Values);
        }
        catch (Exception e) when (e is JsonException or InvalidDataException or ArgumentException)
        {
            warning = "Language settings need review. Defaults are active. The saved data is preserved until you reset it.";
            return LanguageBook.Default;
        }
    }
}

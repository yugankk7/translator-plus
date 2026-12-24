using System.Text;
using System.Text.RegularExpressions;

namespace TLPlus.Core;

internal sealed record Booklet(string Id, string Name, string Shorthand, string Category = "Custom",
    string Description = "", string Author = "", string Version = "1.0", bool Enabled = true,
    string Encounter = "")
{
    internal static string NewId() => Guid.NewGuid().ToString("N");
    internal static readonly Booklet Personal = new("personal", "My glossary", "mine");
    internal static readonly Booklet[] Defaults =
    [
        new("general", "General FFXIV", "general", "General", "Conversation, greetings and player slang.", "TL+"),
        new("pf", "Party Finder", "pf", "General", "Recruitment, progression, schedules, loot and payments.", "TL+"),
        new("raid", "Raiding Fundamentals", "raid", "General", "Roles, abilities, positioning and strategy labels.", "TL+"),
        .. new[] { "UCoB", "UWU", "TEA", "DSR", "TOP", "FRU" }.Select(name =>
            new Booklet(name.ToLowerInvariant(), name, name.ToLowerInvariant(), "Ultimates",
                $"Encounter terminology for {name}.", "TL+", Encounter: name))
    ];
    internal static readonly IReadOnlyDictionary<string, Booklet> Factory = Defaults.ToDictionary(b => b.Id);
    internal bool BuiltIn => Factory.ContainsKey(Id);

    internal void Validate()
    {
        if (!BuiltIn && Id != Personal.Id && (Id.Length != 32 || !Guid.TryParseExact(Id, "N", out _)))
            throw new InvalidDataException("Invalid booklet identifier.");
        if (!Valid(Name, 64) || !Valid(Shorthand, 32) || !Valid(Category, 48) || !Valid(Version, 32) ||
            !Valid(Description, 320, true) || !Valid(Author, 64, true) || !Valid(Encounter, 64, true))
            throw new InvalidDataException("Check name, shorthand, version and category. Use safe single-line values.");
        if (new[] { Name, Shorthand }.Any(x => GlossaryText.Fold(x) == "ALL" ||
                x.Normalize(NormalizationForm.FormKC).Contains(',')))
            throw new InvalidDataException("Names and shorthands cannot contain a comma or be ‘all’.");
    }

    private static bool Valid(string value, int limit, bool optional = false) =>
        optional && value == "" || value != null && value.Length <= limit && ChatText.IsSafeLocal(value)
        && !value.Normalize(NormalizationForm.FormKC).TrimStart().StartsWith('/');
}

internal static partial class GlossaryText
{
    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
    internal static string Normalize(string value) =>
        Spaces().Replace(value.Normalize(NormalizationForm.FormKC).Trim(), " ");
    internal static string Fold(string value) => Normalize(value).ToUpperInvariant();
}

internal enum OverlapKind { Identical, Overlap, Conflict }
internal sealed record Overlap(LanguageRule Rule, OverlapKind Kind);

internal sealed partial class LanguageBook
{
    internal readonly IReadOnlyDictionary<string, Booklet> Booklets;
    private readonly Dictionary<string, int> counts = [];
    private readonly HashSet<string> edited = [];
    private readonly Dictionary<string, string> searchText = [];
    private readonly Dictionary<string, List<LanguageRule>> byForm = new(StringComparer.OrdinalIgnoreCase);

    internal int Count(string id) => counts.GetValueOrDefault(id);
    internal Origin BookletOrigin(Booklet b) => !b.BuiltIn ? Origin.Custom :
        edited.Contains(b.Id) || b with { Enabled = true } != Booklet.Factory[b.Id] ? Origin.Modified : Origin.BuiltIn;

    private void IndexRule(LanguageRule row, string[] keys)
    {
        if (!Booklets.ContainsKey(row.BookId)) throw new InvalidDataException("Missing booklet.");
        counts[row.BookId] = Count(row.BookId) + 1;
        if (row.Origin != Origin.BuiltIn) edited.Add(row.BookId);
        searchText[row.Id] = GlossaryText.Normalize($"{row.Keys}\n{row.Meaning}\n{row.Context}");
        foreach (string key in keys)
        {
            if (!byForm.TryGetValue(key, out var matches)) byForm[key] = matches = [];
            matches.Add(row);
        }
    }

    internal IEnumerable<LanguageRule> Search(string query, string? id = null)
    {
        string term = GlossaryText.Normalize(query);
        return Rules.Where(r => !r.Local && (id == null || r.BookId == id) &&
            (term.Length == 0 || searchText[r.Id].Contains(term, StringComparison.OrdinalIgnoreCase)));
    }

    internal IEnumerable<Overlap> Overlaps(LanguageRule entry, bool ignoreSelf = true)
    {
        var keys = entry.Aliases().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>();
        foreach (var key in keys)
        {
            if (!byForm.TryGetValue(key, out var matches)) continue;
            foreach (var other in matches)
            {
                if (ignoreSelf && entry.Id == other.Id || !seen.Add(other.Id)) continue;
                var same = GlossaryText.Fold(entry.Meaning) == GlossaryText.Fold(other.Meaning) &&
                    GlossaryText.Fold(entry.Context) == GlossaryText.Fold(other.Context);
                yield return new(other, !same ? OverlapKind.Conflict :
                    keys.SetEquals(other.Aliases()) ? OverlapKind.Identical : OverlapKind.Overlap);
            }
        }
    }

    // Batch preview must stay linear even when a file repeats a common alias
    // thousands of times. A null signature denotes multiple existing meanings.
    internal (int Overlapping, int Conflicts) Review(IEnumerable<LanguageRule> incoming)
    {
        static string Signature(LanguageRule row) => GlossaryText.Fold(row.Meaning) + "\n" + GlossaryText.Fold(row.Context);
        Dictionary<string, string?> meanings = new(StringComparer.OrdinalIgnoreCase);
        int overlaps = 0, conflicts = 0;
        foreach (var row in incoming)
        {
            bool found = false;
            var signature = Signature(row);
            foreach (var key in row.Aliases())
            {
                if (!byForm.TryGetValue(key, out var matches)) continue;
                found = true;
                if (!meanings.TryGetValue(key, out var existing))
                {
                    existing = Signature(matches[0]);
                    if (matches.Count > 1 && matches.Skip(1).Any(r => Signature(r) != existing)) existing = null;
                    meanings.Add(key, existing);
                }
                if (existing != signature) { conflicts++; break; }
            }
            if (found) overlaps++;
        }
        return (overlaps, conflicts);
    }

    internal LanguageBook WithRules(IEnumerable<LanguageRule> rules)
    {
        var rows = rules.ToArray();
        // The legacy bucket is implicit until a player customizes its metadata.
        return new(rows, Booklets.Values.Where(b => b != Booklet.Personal ||
            rows.Any(r => !r.Local && r.BookId == b.Id)));
    }

    internal LanguageBook Put(Booklet b) =>
        new(Rules, Booklets.Values.Where(x => x.Id != b.Id).Append(b));

    internal LanguageBook Remove(string id)
    {
        if (Booklets[id].BuiltIn) throw new InvalidDataException("Built-in booklets cannot be deleted.");
        return new(Rules.Where(r => r.Local || r.BookId != id), Booklets.Values.Where(b => b.Id != id));
    }

    internal LanguageBook RestoreBooklet(string id)
    {
        if (!Booklet.Factory.TryGetValue(id, out var original))
            throw new InvalidDataException("Only built-in booklets have defaults.");
        return new(Rules.Where(r => r.Local || r.BookId != id)
            .Concat(LanguageDefaults.Glossary.Where(r => r.BookId == id)),
            Booklets.Values.Select(b => b.Id == id ? original : b));
    }

    // The indexes contain disabled definitions as well. A toggle shares all compiled data.
    private LanguageBook(LanguageBook previous, Dictionary<string, Booklet> booklets)
    {
        Booklets = booklets;
        Rules = previous.Rules;
        counts = previous.counts;
        edited = previous.edited;
        searchText = previous.searchText;
        byForm = previous.byForm;
        terms = previous.terms;
        lengths = previous.lengths;
        exact = previous.exact;
        food = previous.food;
    }

    internal LanguageBook Toggle(bool enabled, IReadOnlySet<string>? ids = null) =>
        new(this, Booklets.Values.ToDictionary(b => b.Id,
            b => ids == null || ids.Contains(b.Id) ? b with { Enabled = enabled } : b, StringComparer.OrdinalIgnoreCase));
}

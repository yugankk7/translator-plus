namespace TLPlus.Core;

// One decision per destination entry. Multiple imported versions of the same
// entry are alternatives, so an import can never overwrite an earlier choice.
internal sealed class MergePlan
{
    internal sealed record Match(LanguageRule Current, LanguageRule[] Imports);

    internal LanguageBook Snapshot { get; }
    internal Booklet Target { get; }
    internal Match[] Matches { get; }
    internal LanguageRule[] Additions { get; }
    internal LanguageRule[] SharedAdditions { get; }
    internal bool IncludeSharedAdditions { get; set; }
    internal int Duplicates { get; }
    internal int Unresolved { get; private set; }
    internal int Replacements { get; private set; }
    internal int NewCount => Additions.Length + (IncludeSharedAdditions ? SharedAdditions.Length : 0);

    // null means undecided, 0 keeps the current entry, 1..N select an import.
    private readonly int?[] choices;
    internal int? Choice(int index) => choices[index];

    private sealed record Entry(LanguageRule Rule, string[] Forms, string Set, string Definition)
    {
        internal static Entry From(LanguageRule row)
        {
            var forms = row.Aliases();
            string set = string.Join('|', forms.Order(StringComparer.OrdinalIgnoreCase));
            string definition = set + "\n" + GlossaryText.Fold(row.Meaning) + "\n" +
                GlossaryText.Fold(row.Context) + "\n" + row.Encounter;
            return new(row, forms, set, definition);
        }
    }

    internal MergePlan(LanguageBook library, Booklet target, IEnumerable<LanguageRule> incoming)
    {
        Snapshot = library;
        Target = target;
        var existing = library.Rules.Where(r => !r.Local && r.BookId == target.Id).Select(Entry.From).ToArray();
        var pending = incoming.Select(Entry.From).ToList();
        Dictionary<LanguageRule, List<LanguageRule>> matches = [];

        // Reserve ID matches before considering aliases, regardless of file order.
        // Queues avoid expanding a common alias into every pair of rows in two large files.
        void Pair(Func<Entry, string[]> keys)
        {
            if (pending.Count == 0) return;
            Dictionary<string, Queue<LanguageRule>> index = new(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in existing)
                foreach (var key in keys(entry))
                {
                    if (!index.TryGetValue(key, out var rows)) index[key] = rows = new();
                    rows.Enqueue(entry.Rule);
                }
            List<Entry> remaining = [];
            foreach (var entry in pending)
            {
                LanguageRule? current = null;
                foreach (var key in keys(entry))
                {
                    if (!index.TryGetValue(key, out var rows)) continue;
                    while (rows.Count > 1 && matches.ContainsKey(rows.Peek())) rows.Dequeue();
                    current ??= rows.Peek();
                    if (!matches.ContainsKey(rows.Peek())) { current = rows.Peek(); break; }
                }
                if (current == null) { remaining.Add(entry); continue; }
                if (!matches.TryGetValue(current, out var versions)) matches[current] = versions = [];
                // Shipped entries must keep their implicit ownership for storage and restore.
                versions.Add(entry.Rule with { Id = current.Id, BookletId = current.BookletId });
            }
            pending = remaining;
        }

        Pair(e => [e.Rule.Id]);
        Pair(e => [e.Definition]);
        Pair(e => [e.Set]);
        Pair(e => e.Forms);
        Matches = matches.Select(pair => new Match(pair.Key, pair.Value.ToArray())).ToArray();
        choices = new int?[Matches.Length];
        Unresolved = Matches.Length;

        // Overlaps solely within the incoming file have no current version to replace.
        List<LanguageRule> additions = [], shared = [];
        HashSet<string> newForms = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> definitions = new(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in pending)
        {
            if (!definitions.Add(entry.Definition)) { Duplicates++; continue; }
            var added = entry.Rule with { Id = Booklet.NewId(), BookletId = target.Id };
            if (newForms.Overlaps(entry.Forms)) shared.Add(added);
            else
            {
                additions.Add(added);
                newForms.UnionWith(entry.Forms);
            }
        }
        Additions = additions.ToArray();
        SharedAdditions = shared.ToArray();
    }

    internal void Choose(int index, int choice)
    {
        var match = Matches[index];
        if (choice < 0 || choice > match.Imports.Length) throw new InvalidDataException("Invalid merge choice.");
        bool Changes(int? value) => value is > 0 && match.Imports[value.Value - 1] != match.Current;
        if (choices[index] == null) Unresolved--;
        if (Changes(choices[index])) Replacements--;
        choices[index] = choice;
        if (Changes(choice)) Replacements++;
    }

    internal void ChooseAll(bool useImport)
    {
        for (int i = 0; i < Matches.Length; i++) Choose(i, useImport ? 1 : 0);
    }

    internal LanguageBook Apply(LanguageBook library)
    {
        if (library != Snapshot) throw new InvalidDataException("The library changed. Review the merge again.");
        if (Unresolved != 0) throw new InvalidDataException("Choose a version for every match first.");
        if (NewCount + Replacements == 0) return library;
        Dictionary<string, LanguageRule> replacements = [];
        for (int i = 0; i < Matches.Length; i++)
            if (choices[i] is int choice && choice > 0)
                replacements.Add(Matches[i].Current.Id, Matches[i].Imports[choice - 1]);
        var rows = library.Rules.Select(r => replacements.GetValueOrDefault(r.Id, r)).Concat(Additions);
        return new(IncludeSharedAdditions ? rows.Concat(SharedAdditions) : rows, library.Booklets.Values);
    }
}

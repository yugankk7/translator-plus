using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TLPlus.Core;

// The wire format deliberately has no Settings, local dictionary or command fields.
internal sealed record BookletFile(int SchemaVersion, Booklet Booklet, BookletFile.Entry[] Entries)
{
    internal const int MaxBytes = 4 * 1024 * 1024;
    internal const int MaxEntries = 10000;
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        MaxDepth = 8,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
    };

    internal sealed record Entry(string Id, string[] English, string[] Japanese, string Meaning,
        string Context = "", bool Enabled = true, string Encounter = "", bool Distinctive = false)
    {
        internal LanguageRule Rule(Booklet book)
        {
            if ((Id.Length != 32 || !Guid.TryParseExact(Id, "N", out _)) &&
                (!LanguageDefaults.All.TryGetValue(Id, out var builtin) || builtin.Local || builtin.BookId != book.Id))
                throw new InvalidDataException("Invalid or reserved entry ID.");
            if (English.Length + Japanese.Length is < 1 or > 8 ||
                English.Concat(Japanese).Any(k => k == null || k.Length > 64 ||
                    GlossaryText.Normalize(k).Contains('|')))
                throw new InvalidDataException("Use 1–8 individual terms per entry.");
            var duty = TLPlus.Core.Encounter.Any;
            if (Encounter != "" && (!Enum.TryParse(Encounter, out duty) || !Enum.IsDefined(duty) || duty.ToString() != Encounter))
                throw new InvalidDataException("Invalid entry scope. Use the booklet for custom encounter names.");

            bool factory = LanguageDefaults.All.TryGetValue(Id, out var original);
            var row = new LanguageRule(Id, string.Join('|', English.Concat(Japanese)), Meaning, duty, Enabled: Enabled,
                BookletId: factory ? null : book.Id, Context: Context, EnglishCount: English.Length, Distinctive: Distinctive);
            if (row.Error() is { } error) throw new InvalidDataException(error);
            if (original != null)
            {
                var (en, jp) = original.Forms();
                if (English.SequenceEqual(en) && Japanese.SequenceEqual(jp))
                    row = row with { Keys = original.Keys, EnglishCount = original.EnglishCount };
            }
            return row;
        }
    }

    internal static BookletFile From(LanguageBook library, string id) =>
        new(1, library.Booklets[id], library.Rules.Where(r => !r.Local && r.BookId == id).Select(r =>
        {
            var (en, jp) = r.Forms();
            return new Entry(r.Id, en, jp, r.Meaning, r.Context, r.Enabled,
                r.Encounter == Encounter.Any ? "" : r.Encounter.ToString(), r.Distinctive);
        }).ToArray());

    internal string Json()
    {
        if (Entries.Length > MaxEntries) throw new InvalidDataException("Too many entries for a shared file.");
        var text = JsonSerializer.Serialize(this, Options);
        CheckSize(text);
        return text;
    }

    private static void CheckSize(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxBytes || Encoding.UTF8.GetByteCount(text) > MaxBytes)
            throw new InvalidDataException("Expected a non-empty booklet up to 4 MiB.");
    }

    internal static BookletFile Parse(string json)
    {
        CheckSize(json);
        try
        {
            var file = JsonSerializer.Deserialize<BookletFile>(json, Options);
            if (file?.SchemaVersion != 1) throw new InvalidDataException("Unsupported booklet schema version.");
            file.Booklet.Validate();
            if (file.Entries.Length > MaxEntries) throw new InvalidDataException("Too many entries.");
            HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
            foreach (var e in file.Entries)
            {
                if (e == null || !ids.Add(e.Id)) throw new InvalidDataException("Invalid entry or duplicate entry ID.");
                e.Rule(file.Booklet);
            }
            return file;
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException("Malformed booklet. Check required fields, types and identifiers.", e);
        }
    }

    private static string LocalPath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(@"\\") || path.StartsWith("//") || path.Contains("://") || path.AsSpan(2).Contains(':'))
            throw new InvalidDataException("Enter a full local path ending in .json.");
        return Path.GetFullPath(path);
    }

    internal static BookletFile Read(string path)
    {
        using var input = File.OpenRead(LocalPath(path));
        if (input.Length > MaxBytes) throw new InvalidDataException("Booklets must be at most 4 MiB.");
        var bytes = new byte[input.Length];
        input.ReadExactly(bytes);
        return Parse(new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'));
    }

    internal void Write(string path)
    {
        var bytes = Encoding.UTF8.GetBytes(Json());
        using var output = new FileStream(LocalPath(path), FileMode.CreateNew, FileAccess.Write);
        output.Write(bytes);
    }

    internal (int Overlapping, int Conflicts) Review(LanguageBook library) =>
        library.Review(Entries.Select(e => e.Rule(Booklet)));

    // A merge is additive. Index just the destination, including disabled entries.
    // Track accepted rows too so repeated definitions in one file stay idempotent.
    internal MergePlan PlanMerge(LanguageBook library, string destination, bool includeShared = false)
    {
        if (!library.Booklets.TryGetValue(destination, out var target))
            throw new InvalidDataException("Choose an existing destination booklet.");
        HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> definitions = [];
        HashSet<string> forms = new(StringComparer.OrdinalIgnoreCase);
        List<LanguageRule> additions = [];
        int duplicates = 0, shared = 0;

        static string Definition(LanguageRule row, string[] keys) =>
            string.Join('|', keys.Order(StringComparer.OrdinalIgnoreCase)).ToUpperInvariant() + "\n" +
            GlossaryText.Fold(row.Meaning) + "\n" + GlossaryText.Fold(row.Context) + "\n" + row.Encounter;

        foreach (var row in library.Rules.Where(r => !r.Local && r.BookId == target.Id))
        {
            var keys = row.Aliases();
            ids.Add(row.Id);
            definitions.Add(Definition(row, keys));
            forms.UnionWith(keys);
        }
        foreach (var entry in Entries)
        {
            var row = entry.Rule(Booklet);
            var keys = row.Aliases();
            var definition = Definition(row, keys);
            if (ids.Contains(row.Id) || definitions.Contains(definition))
            {
                duplicates++;
                continue;
            }
            if (forms.Overlaps(keys))
            {
                shared++;
                if (!includeShared) continue;
            }
            definitions.Add(definition);
            forms.UnionWith(keys);
            additions.Add(row with { Id = Booklet.NewId(), BookletId = target.Id });
        }
        return new(library, target, additions.ToArray(), duplicates, shared);
    }

    internal sealed record MergePlan(LanguageBook Snapshot, Booklet Target, LanguageRule[] Additions,
        int Duplicates, int Shared)
    {
        internal LanguageBook Apply(LanguageBook library)
        {
            if (library != Snapshot) throw new InvalidDataException("The library changed. Review the merge again.");
            return Additions.Length == 0 ? library : new(library.Rules.Concat(Additions), library.Booklets.Values);
        }
    }

    // All operations construct a validated candidate. The caller persists and
    // publishes it only after explicit confirmation and a successful save.
    internal LanguageBook Apply(LanguageBook library, ImportMode mode, string? copyId = null)
    {
        bool exists = library.Booklets.TryGetValue(Booklet.Id, out var current);
        if (mode == ImportMode.New && exists || mode == ImportMode.Replace && !exists || !Enum.IsDefined(mode))
            throw new InvalidDataException("Booklet ID already in use or missing. Review the import mode.");
        var target = Booklet;
        var rows = Entries.Select(e => e.Rule(Booklet)).ToArray();
        if (mode == ImportMode.Copy)
        {
            string id = copyId ?? Booklet.NewId();
            if (library.Booklets.ContainsKey(id)) throw new InvalidDataException("Duplicate booklet ID.");
            target = Booklet with
            {
                Id = id, Name = Booklet.Name[..Math.Min(54, Booklet.Name.Length)] + " (copy)",
                Shorthand = "copy-" + id[..8], Enabled = false
            };
            rows = rows.Select(r => r with { Id = Booklet.NewId(), BookletId = id }).ToArray();
        }
        if (mode == ImportMode.Replace)
        {
            target = target with { Enabled = current!.Enabled };
            if (target.BuiltIn && LanguageDefaults.Glossary.Any(r => r.BookId == target.Id && !rows.Any(x => x.Id == r.Id)))
                throw new InvalidDataException("Missing built-in entries. Import this version as a separate copy.");
        }
        var merged = new LanguageBook(library.Rules.Where(r => r.Local || r.BookId != target.Id).Concat(rows),
            library.Booklets.Values.Where(b => b.Id != target.Id).Append(target));
        return merged;
    }
}

internal enum ImportMode { New, Replace, Copy }

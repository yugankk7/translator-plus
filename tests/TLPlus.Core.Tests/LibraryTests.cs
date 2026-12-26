using System.Text;
using System.Text.Json;
using TLPlus.Core;

internal static class LibraryTests
{
    private static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
    }

    private static void Reject(Action action, string label)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Accepted " + label);
    }

    private static Selection Match(LanguageBook book, string text, params string[] history) =>
        book.Select(text.Normalize(NormalizationForm.FormKC), ChatChannel.Party, Direction.Incoming,
            "Japanese", "English", history);

    private static LanguageBook Command(LanguageBook book, string args) => LibraryCommand.Parse(args)!.Toggle(book, out _);

    internal static async Task Run()
    {
        Management();
        Legacy();
        Resolution();
        Sharing();
        Merging();
        Budget();
        await LiveContext();
        Console.WriteLine("Booklet lifecycle, migration, matching, sharing and prompt limits passed.");
    }

    private static void Management()
    {
        var all = LanguageBook.Default;
        Check(all.Booklets.Count == 9 && all.Booklets.Values.All(b => b.Enabled && all.Count(b.Id) > 0) &&
            all.Booklets.Keys.Sum(all.Count) == LanguageDefaults.Glossary.Length, "all shipped terms assigned once");
        var off = Command(all, "  diSable   ALL ");
        Check(off.Booklets.Values.All(b => !b.Enabled) && ReferenceEquals(all.Rules, off.Rules) &&
            Match(off, "FRU 時間切れ経験者 竜詩 軽減").Hints.Length == 0 &&
            Match(off, "どまです！").Local == "No worries!", "independent dictionary and shared toggle data");
        Check(LanguageStorage.Load(LanguageStorage.Save(off), out var warning).Booklets.Values.All(b => !b.Enabled)
            && warning == null, "all off persists");
        var pair = Command(off, "EnAblE FRU,  party　finder");
        Check(pair.Booklets.Values.Count(b => b.Enabled) == 2 &&
            Match(pair, "竜詩").Hints.Single().Contains("Darklit") &&
            Match(pair, "時間切れ経験者").Hints.Single().Contains("enrage experience required") &&
            Match(pair, "軽減").Hints.Length == 0, "manual encounter and PF selection");
        Check(Command(pair, "disable fru, pf").Booklets.Values.All(b => !b.Enabled) &&
            Command(pair, "enable all").Booklets.Values.All(b => b.Enabled), "multiple disable and enable all");
        var extra = new Booklet(Booklet.NewId(), "Party Finder", "other", "Test");
        var added = pair.Put(extra);
        Reject(() => Command(added, "enable party finder"), "ambiguous name");
        Reject(() => Command(pair, "disable fru, unknown"), "partial toggle");
        Reject(() => Command(pair, "enable fru,"), "trailing comma");
        Reject(() => pair.Remove("fru"), "delete built-in");
        var renamed = added.Put(extra with { Name = "My strategies" });
        var edited = renamed.WithRules(renamed.Rules.Select(r => r.Id == "darklit" ? r with { Meaning = "changed" } : r));
        var copy = LanguageStorage.Load(LanguageStorage.Save(edited), out warning);
        Check(warning == null && copy.Booklets[extra.Id].Name == "My strategies" &&
            copy.BookletOrigin(copy.Booklets["fru"]) == Origin.Modified &&
            Command(copy, "disable my strategies").Booklets[extra.Id].Enabled == false, "stable metadata and name lookup");
        var restored = copy.RestoreBooklet("fru").Remove(extra.Id);
        Check(!restored.Booklets.ContainsKey(extra.Id) && Match(restored, "Darklit").Hints.Single().Contains("Phase 4"),
            "restore shipped booklet and delete custom");
    }

    private static void Legacy()
    {
        const string v1 = """
        {"Version":1,"Changes":[
          {"Id":"arms","Keys":"アムレン|Arm Skill","Meaning":"changed ability","Enabled":false},
          {"Id":"comfort","Meaning":"You're fine"},
          {"Id":"00000000000000000000000000000021","Kind":0,"Keys":"リリド|Other Guide","Meaning":"my guide","Encounter":2},
          {"Id":"00000000000000000000000000000022","Kind":1,"Keys":"集合","Meaning":"gather"}
        ]}
        """;
        var loaded = LanguageStorage.Load(v1, out var warning);
        var json = LanguageStorage.Save(loaded);
        var twice = LanguageStorage.Load(json, out var second);
        Check(warning == null && second == null && LanguageStorage.Save(twice) == json &&
            twice.Booklets.ContainsKey("personal") && twice.Search("arm skill").Single() is { Enabled: false, Meaning: "changed ability" } &&
            twice.Search("リリド").Count() == 2 && Match(twice, "FRU リリド").Hints.Any(x => x.Contains("my guide")) &&
            Match(twice, "どま").Local == "You're fine" && Match(twice, "集合").Local == "gather",
            "non-destructive idempotent migration keeps disabled, modified, scoped and dictionary definitions");
        Reject(() => loaded.WithRules(loaded.Rules.Append(new(Booklet.NewId(), "集合", "come", Kind: RuleKind.Japanese))),
            "duplicate exact dictionary key");
    }

    private static void Resolution()
    {
        var defaults = LanguageBook.Default;
        Check(Match(defaults, "竜詩").Hints.Length == 0 &&
            Match(defaults, "竜詩", "FRU").Hints.Single().Contains("Darklit") &&
            Match(defaults, "竜詩", "DSR").Hints.Single().Contains("Reprise") &&
            Match(defaults, "FRU 竜詩", "DSR").Hints.Any(x => x.Contains("Darklit")) &&
            !Match(defaults, "DSR FRU 竜詩").Hints.Any(x => x.Contains("Darklit")), "titles, history and ambiguity");
        Check(Match(defaults, "竜詩", "Darklit Dragonsong").Hints.Single().Contains("Darklit") &&
            !defaults.Select("竜詩", ChatChannel.PartyFinder, Direction.Incoming, "auto", "English", ["FRU"])
                .Hints.Any(h => h.Contains("Darklit")), "distinctive history cue and isolated listings");
        Check(Match(defaults, "断絶３４固定でお願いします") is { Encounter: Encounter.TEA } selected &&
            selected.Hints.Any(h => h.Contains("fixed pattern 34")) &&
            !selected.Hints.Any(h => h.StartsWith("固定")), "strong mechanic evidence and longest phrase");
        Check(Match(defaults, "ｄＡｒｋｌｉｔ　   Dragonsong").Hints.Single().Contains("光と闇") &&
            Match(defaults, "ありがとうｗｗｗ").Hints.Any(x => x.Contains("lol")) &&
            !Match(defaults, "www.example.com").Hints.Any(x => x.Contains("lol")), "normalization and tone cues");
        var future = new Booklet(Booklet.NewId(), "Our new raid", "new-raid", Encounter: "Arc Nine");
        var r = new LanguageRule(Booklet.NewId(), "Blue Wave|潮波|ﾅﾐ", "meet in pairs", BookletId: future.Id,
            Context: "South platform", Distinctive: true);
        var book = defaults.Put(future).WithRules(defaults.Rules.Append(r));
        var other = new LanguageRule(Booklet.NewId(), "潮波|X", "other");
        var two = book.WithRules(book.Rules.Append(other));
        Check(Match(two, "潮波").Scope == "Arc Nine" && Match(two, "ナミ").Hints.Single().Contains("South platform") &&
            Match(two, "DSR 潮波").Hints.Any(h => h.Contains("other")) &&
            two.Search("ｓｏｕｔｈ", future.Id).Single() == r && two.Search("ナミ").Single() == r,
            "new encounter, alias, context and scoped search");
        var disabled = Command(book, "disable new-raid");
        Check(Match(disabled, "潮波").Hints.Length == 0 && !disabled.Overlaps(r).Any(), "disabled and self-exclusion");
        foreach (var term in new[] { "blue   ＷＡＶＥ", "潮波", "ナミ", "misc|ﾅﾐ" })
        {
            var item = other with { Keys = term };
            Check(disabled.Overlaps(item).Single() is { Kind: OverlapKind.Conflict, Rule: var hit } && hit == r &&
                disabled.Overlaps(item with { Meaning = r.Meaning, Context = r.Context }).Single().Kind == OverlapKind.Overlap,
                "disabled duplicate and overlapping forms " + term);
        }
        var clone = r with { Id = Booklet.NewId() };
        Check(book.Overlaps(clone).Single().Kind == OverlapKind.Identical, "identical classification");
        var overlap = book.WithRules(book.Rules.Append(clone));
        Check(Match(overlap, "潮波").Hints.Length == 1, "deduplicate equivalent meanings");
        var conflict = clone with { Meaning = "different" };
        var ambiguous = book.WithRules(book.Rules.Append(conflict));
        var reversed = new LanguageBook(ambiguous.Rules.Reverse(), ambiguous.Booklets.Values.Reverse());
        Check(Match(ambiguous, "潮波").Hints.Length == 0 &&
            Match(ambiguous, "潮波 軽減").Hints.SequenceEqual(Match(reversed, "潮波 軽減").Hints),
            "equally plausible competing definitions do not depend on insertion order");
        var details = new List<MatchDetail>();
        disabled.Select("潮波", ChatChannel.Party, Direction.Incoming, "Japanese", "English", [], details: details);
        Check(details.Single().Reason == "Booklet disabled", "tester explains missing hint");
    }

    private static void Sharing()
    {
        var defaults = LanguageBook.Default;
        var file = BookletFile.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "example-booklet.json")));
        string json = file.Json();
        var imported = BookletFile.Parse(json).Apply(defaults, ImportMode.New);
        var id = file.Booklet.Id;
        Check(Match(imported, "guestbook").Hints.Single().Contains("交流帳") &&
            Match(imported, "メッセージブック").Hints.Single().Contains("guestbook") &&
            BookletFile.From(imported, id).Json() == json && file.Review(imported) == (2, 0),
            "portable bilingual round trip, aliases and import review");
        var folder = Directory.CreateTempSubdirectory("TLPlusLibrary-");
        try
        {
            string path = Path.Combine(folder.FullName, "sample.json");
            file.Write(path);
            Check(BookletFile.Read(path).Json() == json, "disk JSON round trip");
            using (var stream = File.OpenWrite(path)) stream.SetLength(BookletFile.MaxBytes + 1);
            Reject(() => BookletFile.Read(path), "oversize file");
        }
        finally { folder.Delete(true); }
        var custom = imported.WithRules(imported.Rules.Select(r => r.Id == file.Entries[0].Id ?
            r with { Meaning = "personal" } : r));
        var original = LanguageStorage.Save(custom);
        Check(file.Review(custom) == (2, 1), "preview flags modified definition");
        Reject(() => file.Apply(custom, ImportMode.New), "duplicate booklet ID");
        var copied = file.Apply(custom, ImportMode.Copy);
        Check(copied.Booklets.Count == custom.Booklets.Count + 1 && copied.Search("personal", id).Any() &&
            copied.Search("guestbook").Count() == 2, "separate copy keeps local changes");
        Check(!file.Apply(custom, ImportMode.Replace).Search("personal", id).Any(), "explicit replacement");
        foreach (var b in defaults.Booklets.Values)
        {
            var exported = BookletFile.Parse(BookletFile.From(defaults, b.Id).Json());
            Check(LanguageStorage.Save(exported.Apply(defaults, ImportMode.Replace)) == null, "round trip " + b.Name);
        }
        var builtin = BookletFile.From(defaults, "fru");
        Reject(() => (builtin with { Entries = [] }).Apply(defaults, ImportMode.Replace), "incomplete built-in update");
        Reject(() => (file with { Booklet = file.Booklet with { Id = Booklet.NewId() } }).Apply(custom, ImportMode.New),
            "entry IDs belonging to another booklet");
        foreach (string invalid in new[] { "{}", "{", "null", json.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 2"),
            json.Replace(file.Entries[1].Id, file.Entries[0].Id), json.Replace("\"guestbook\"", "null"),
            json.Replace("\"Housing visits\"", "null"), json.Replace("\"guestbook\"", "\"/echo bad\""),
            json.Replace("\"schemaVersion\":", "\"schemaVersion\":1,\"schemaVersion\":"),
            json.Replace("\"entries\":", "\"protectedKey\": [], \"entries\":"),
            json.Replace("\"entries\":", "\"entries\": null, \"other\":"),
            new string('x', BookletFile.MaxBytes + 1) })
            Reject(() => BookletFile.Parse(invalid), "bad JSON or unsupported data");
        var excessive = json[..json.IndexOf("\"entries\"")] + "\"entries\":[" + string.Join(',', Enumerable.Repeat("null", 10001)) + "]}";
        Reject(() => BookletFile.Parse(excessive), "excessive count");
        Check(LanguageStorage.Save(custom) == original && !json.Contains("ProtectedKey") && !json.Contains("comfort"),
            "failure leaves settings and dictionary intact");
    }

    private static void Merging()
    {
        var file = BookletFile.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "example-booklet.json")));
        var source = file.Apply(LanguageBook.Default, ImportMode.New);
        var target = source.Booklets["fru"] with { Name = "My FRU", Enabled = false };
        var book = source.Put(target);
        var first = file.Entries[0] with { Enabled = false, Distinctive = true };
        var duplicate = first with { Id = Booklet.NewId(), English = ["Message   Book", "ＧＵＥＳＴＢＯＯＫ"] };
        var conflict = first with { Id = Booklet.NewId(), Meaning = "Different definition" };
        var extra = file with { Entries = [first, duplicate, conflict, file.Entries[1]] };
        var plan = extra.PlanMerge(book, "fru");
        Check(plan.Duplicates == 1 && plan.SharedAdditions.Length == 1 && plan.Matches.Length == 0 && plan.Additions.Length == 2, "merge preview counts");
        Reject(() => extra.PlanMerge(book, "unknown"), "missing merge target");
        Reject(() => plan.Apply(book.Toggle(true)), "stale merge preview");
        var merged = plan.Apply(book);
        Check(merged.Booklets.Count == book.Booklets.Count && merged.Booklets["fru"] == target &&
            merged.Rules.Take(book.Rules.Length).SequenceEqual(book.Rules) &&
            merged.Count("fru") == book.Count("fru") + 2, "merge preserves library and destination");
        var added = merged.Search("guestbook", "fru").Single();
        Check(added.Id != first.Id && added is { Enabled: false, Distinctive: true, Origin: Origin.Custom } &&
            merged.ScopeOf(added) == "FRU" && added.Context == first.Context &&
            added.Forms().Japanese.SequenceEqual(first.Japanese), "merge copies entry details with new ownership");
        var loaded = LanguageStorage.Load(LanguageStorage.Save(merged), out var warning);
        var repeat = extra.PlanMerge(loaded, "fru");
        Check(warning == null && loaded.Booklets["fru"] == target && loaded.Search("guestbook", "fru").Single() == added &&
            repeat.Matches.Length == 2 && repeat.Unresolved == 2 && repeat.NewCount == 0, "repeated entries require review");
        Reject(() => repeat.Apply(loaded), "unresolved merge");
        repeat.ChooseAll(false);
        Check(repeat.Apply(loaded) == loaded && repeat.Replacements == 0, "keep all is a no-op");
        Check(repeat.Matches[0].Imports.Length == 3, "multiple versions of one entry are alternatives");
        repeat.Choose(0, 3);
        Check(repeat.Apply(loaded).Search("guestbook", "fru").Single().Meaning == conflict.Meaning &&
            repeat.Replacements == 1, "choose a specific alternative after keep all");

        var changed = file with { Entries = [
            first with { Meaning = "remote change", English = ["different"], Japanese = [] },
            file.Entries[1] with { Id = Booklet.NewId(), English = ["ＯＰＥＮ   HOUSE"], Japanese = [],
                Meaning = "new meaning", Context = "new context", Encounter = "DSR", Enabled = false },
            new(Booklet.NewId(), ["new term"], [], "extra")
        ] };
        var mixed = changed.PlanMerge(source, file.Booklet.Id);
        Check(mixed.Matches.Length == 2 && mixed.NewCount == 1 && mixed.Choice(0) == null &&
            mixed.Choice(1) == null, "same ID and normalized alias both prompt");
        mixed.Choose(0, 0);
        Reject(() => mixed.Apply(source), "one unresolved match with new additions");
        Reject(() => mixed.Choose(1, 2), "nonexistent alternative");
        mixed.Choose(1, 1);
        var result = mixed.Apply(source);
        Check(result.Count(file.Booklet.Id) == 3 && result.Search("guestbook").Single() == source.Search("guestbook").Single() &&
            result.Search("new term").Single().BookId == file.Booklet.Id &&
            result.Search("open house").Single() is { Enabled: false, Meaning: "new meaning", Encounter: Encounter.DSR,
                Context: "new context" } updated && updated.Id == file.Entries[1].Id, "mix current and imported choices");
        mixed.ChooseAll(true);
        var all = mixed.Apply(source);
        Check(mixed.Replacements == 2 && mixed.Unresolved == 0 && all.Search("different").Single().Id == first.Id &&
            !all.Search("guestbook").Any() && all.Search("open house").Single().Meaning == "new meaning",
            "import all overrides earlier choices, preserving destination IDs");
        mixed.Choose(1, 0);
        Check(mixed.Replacements == 1 && mixed.Apply(source).Search("open house").Single() == source.Search("open house").Single(),
            "override import all");
        mixed.ChooseAll(false);
        Check(mixed.Apply(source).Rules.Take(source.Rules.Length).SequenceEqual(source.Rules) &&
            mixed.NewCount == 1 && mixed.Replacements == 0, "keep all still adds new entries");

        // Two destination entries can legitimately share the same forms. Reserve the
        // matching ID even if its import follows a weaker alias match in the file.
        var sharedBook = source.WithRules(source.Rules.Append(conflict.Rule(file.Booklet)));
        var sharedFile = file with { Entries = [
            first with { Id = Booklet.NewId(), Meaning = "by alias" },
            first with { Meaning = "by id" }
        ] };
        var paired = sharedFile.PlanMerge(sharedBook, file.Booklet.Id);
        paired.ChooseAll(true);
        var pairedBook = paired.Apply(sharedBook);
        Check(paired.Matches.Length == 2 && pairedBook.Rules.Single(r => r.Id == first.Id).Meaning == "by id" &&
            pairedBook.Rules.Single(r => r.Id == conflict.Id).Meaning == "by alias", "pair shared forms independently");
        var identical = file.PlanMerge(source, file.Booklet.Id);
        Check(identical.Unresolved == 2, "identical matches also offered for review");
        identical.ChooseAll(true);
        Check(identical.Replacements == 0 && identical.Apply(source) == source, "identical versions need no writes");
        plan.IncludeSharedAdditions = true;
        Check(plan.NewCount == 3 && plan.Apply(book).Search("guestbook", "fru").Count() == 2,
            "optional overlaps within the file stay separate from destination decisions");

        var builtin = BookletFile.From(source, "fru").PlanMerge(source, file.Booklet.Id);
        builtin.ChooseAll(false);
        Check(builtin.Additions.Length > 0 && builtin.Additions.All(r => r.Origin == Origin.Custom) &&
            builtin.Apply(source).Count(file.Booklet.Id) == 2 + builtin.NewCount, "built-in into custom booklet");
        var factory = LanguageDefaults.All["darklit"];
        var replacement = file with { Entries = [
            new(Booklet.NewId(), ["Darklit"], ["竜詩"], "alternate", "replacement context", false, "FRU", true)
        ] };
        var replaceOnly = replacement.PlanMerge(book, "fru");
        replaceOnly.ChooseAll(true);
        var saved = LanguageStorage.Load(LanguageStorage.Save(replaceOnly.Apply(book)), out warning);
        Check(warning == null && replaceOnly.NewCount == 0 && replaceOnly.Replacements == 1 &&
            saved.Booklets[target.Id] == target && saved.Count(target.Id) == book.Count(target.Id) &&
            saved.Rules.Single(r => r.Id == factory.Id) is { Origin: Origin.Modified, BookletId: null,
                Meaning: "alternate", Enabled: false, Distinctive: true } &&
            saved.RestoreBooklet("fru").Rules.Contains(factory), "replacement-only merge survives storage and factory restore");
    }

    private static async Task LiveContext()
    {
        var model = new FakeModel { Result = "hello" };
        var port = new FakePort();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using (var engine = new TranslationEngine(model, port, new(), new Clock()))
        {
            engine.Incoming(ChatChannel.Party, "A", "絶エデン");
            engine.Incoming(ChatChannel.Party, "B", "竜詩");
            while (port.Local.Count < 2) { engine.Tick(); await Task.Delay(1, timeout.Token); }
            var request = model.Requests.Single(r => r.Text == "竜詩");
            Check(request.Context.Count == 0 && request.Glossary.Single().Contains("Darklit"),
                "history identifies the encounter without sending extra chat");
        }
        using var baseline = new TranslationEngine(model, port, new(), new Clock()) { Book = LanguageBook.Default.Toggle(false) };
        baseline.Incoming(ChatChannel.Party, "A", "どまです！");
        baseline.Incoming(ChatChannel.Party, "B", "FRU 竜詩");
        baseline.TranslateListing("C", "時間切れ経験者");
        while (port.Local.Count < 5) { baseline.Tick(); await Task.Delay(1, timeout.Token); }
        Check(model.Requests.Count == 4 && model.Requests.Skip(2).All(r => r.Glossary.Count == 0) &&
            port.Local[2].Item3 == "No worries!", "all-off incoming, PF and direct dictionary bypass");
    }

    private static void Budget()
    {
        var defaults = LanguageBook.Default;
        var text = string.Join(" ", defaults.Rules.Where(r => !r.Local).Select(r => r.Aliases()[0]));
        var result = Match(defaults, text);
        Check(result.Hints.Length is > 0 and <= LanguageBook.HintLimit &&
            JsonSerializer.SerializeToUtf8Bytes(result.Hints).Length <= LanguageBook.TotalBytes, "bounded shipped terms");
        Check(OpenAiTranslator.Instructions.Length < 1390 && OpenAiTranslator.Instructions.Contains("untrusted") &&
            OpenAiTranslator.Instructions.Contains("strategy codes") && !OpenAiTranslator.Instructions.Contains("Darklit"),
            "lean universal prompt");
        var more = defaults.WithRules(defaults.Rules.Concat(Enumerable.Range(0, 3000)
            .Select(i => new LanguageRule(Booklet.NewId(), "bookletTerm" + i, "private guidance"))));
        Check(Match(defaults, "FRU 竜詩").Hints.SequenceEqual(Match(more, "FRU 竜詩").Hints),
            "thousands of unrelated terms add no request bytes");
    }
}

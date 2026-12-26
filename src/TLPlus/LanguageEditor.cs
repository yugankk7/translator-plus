using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using RebornMaterial;
using TLPlus.Core;

namespace TLPlus;

// Only an explicit edit or toggle publishes a snapshot. Unsaved fields in
// other settings pages are independent of library transactions.
internal sealed partial class LanguageEditor
{
    private static readonly M3Segment[] Sections = [new("Translation Library"), new("Local Dictionary")];
    private static readonly string[] Origins = ["All origins", "Built-in", "Modified", "Custom"];
    private static readonly string[] Duties = Enum.GetNames<Encounter>();
    private static readonly string[] Filters = ["All encounters", "General", .. Duties.Skip(1)];
    private static readonly string[] Channels = Enum.GetValues<ChatChannel>().Select(c => c.Label()).ToArray();
    private static readonly string[] ChatChannels = Channels[..^1];
    private static readonly string[] Scopes = ["Any chat", .. Channels];
    private static readonly string[] Pairs = ["Japanese → English", "English → Japanese"];
    private static readonly string[] Routes = ["Incoming", "Outgoing /tl", "Party Finder"];
    private readonly string? original;
    private readonly Action<LanguageBook>? publish;
    private string english = "", japanese = "", contextText = "";
    private bool distinctive;
    private LanguageRule? checkedEntry;
    private Overlap[] overlaps = [];
    private string? warning;
    private string message = "", query = "";
    private int section, origin, encounter, scope;
    internal bool ShowingDictionary => section == 1;
    private bool dirty, filters, confirm, preview;
    private LanguageRule[]? visible;
    private LanguageRule? edit;
    private string keys = "", meaning = "", plural = "";
    private int editChannel, editEncounter, editPair;
    private bool editEnabled;
    private string sample = "", lastPreview = "", previewError = "";
    private int route, simulated, pair, channel;
    private Selection? result;
    private readonly List<MatchDetail> details = [];
    private string normalized = "", output = "";
    internal LanguageBook Draft { get; private set; }
    private Task<LanguageBook>? rebuilding;
    private LanguageBook? baseline;
    private Action? afterSave;
    internal bool Saving => rebuilding != null;
    internal bool Editing => edit != null || editingBook != null || sharing || Saving;

    internal LanguageEditor(string? saved)
    {
        original = saved;
        Draft = LanguageStorage.Load(saved, out warning);
    }

    // The active book is immutable. Share it until a draft edit creates a new snapshot.
    internal LanguageEditor(string? saved, LanguageBook current, string? loadWarning, Action<LanguageBook>? publish = null)
    {
        original = saved;
        this.publish = publish;
        Draft = current;
        warning = loadWarning;
    }

    internal string? Save() => dirty ? LanguageStorage.Save(Draft) : original;

    internal void Sync(LanguageBook next)
    {
        Draft = next;
        dirty = true;
        visible = null;
        overview = null;
        checkedEntry = null;
        lastPreview = "";
        message = "";
    }

    private bool Change(Func<LanguageBook> change)
    {
        try
        {
            var candidate = change();
            publish?.Invoke(candidate);
            Sync(candidate);
            return true;
        }
        catch (InvalidDataException e) { message = e.Message; }
        catch (ArgumentException) { message = "Invalid text. Check the source and translation."; }
        catch (Exception) { message = "Could not save to plugin storage. The change was not applied."; }
        return false;
    }

    // Workers receive immutable definitions only. Apply and persistence belong
    // to the framework thread. A command can supersede an in-progress rebuild.
    private bool Rebuild(Func<LanguageBook, LanguageBook> build, Action? done = null, bool large = false)
    {
        var snapshot = Draft;
        if (Saving) return false;
        if (publish != null && (large || snapshot.Rules.Length > 500))
        {
            baseline = snapshot;
            afterSave = done;
            rebuilding = Task.Run(() => build(snapshot));
            return true;
        }
        if (!Change(() => build(snapshot))) return false;
        done?.Invoke();
        return true;
    }

    internal void FinishPending()
    {
        if (rebuilding is not { IsCompleted: true } task) return;
        var originalBook = baseline;
        var done = afterSave;
        rebuilding = null;
        baseline = null;
        afterSave = null;
        if (Draft != originalBook)
        {
            _ = task.Exception;
            message = "The library changed during this edit. Review it and save again.";
            return;
        }
        if (Change(() => task.GetAwaiter().GetResult())) done?.Invoke();
    }

    internal bool Apply(LanguageRule row, Action? done = null) => Rebuild(book =>
        book.WithRules(book.Rules.Any(r => r.Id == row.Id)
            ? book.Rules.Select(r => r.Id == row.Id ? row : r) : book.Rules.Append(row)), done);

    internal bool Restore(LanguageRule row, Action? done = null) => LanguageDefaults.All.TryGetValue(row.Id, out var factory)
        ? Apply(factory, done) : Rebuild(book => book.WithRules(book.Rules.Where(r => r.Id != row.Id)), done);

    private void Start(LanguageRule r)
    {
        edit = r;
        keys = r.Keys;
        if (!r.Local)
        {
            var forms = r.Forms();
            english = string.Join('|', forms.English);
            japanese = string.Join('|', forms.Japanese);
            contextText = r.Context;
            distinctive = r.Distinctive;
            checkedEntry = null;
        }
        meaning = r.Meaning;
        plural = r.Plural ?? "";
        editEnabled = r.Enabled;
        editEncounter = (int)r.Encounter;
        editChannel = (int?)r.Channel + 1 ?? 0;
        editPair = r.Japanese ? 0 : 1;
        message = "";
    }

    private static float Width => ImGui.GetContentRegionAvail().X;
    private static float Scale => ImGui.GetFontSize() / 17f;
    private static void Beside(float needed)
    {
        if (Width > needed * Scale) ImGui.SameLine();
    }

    internal void Draw()
    {
        if (Saving) { ImGui.TextDisabled("Saving library…"); return; }
        if (warning != null)
        {
            ImGui.TextWrapped(warning);
            if (!confirm)
                confirm = M3Widgets.Button("recover", "Reset language data…");
            else
            {
                if (M3Widgets.Button("reset", "Discard unreadable data", M3ButtonStyle.Danger))
                {
                    if (Change(() => LanguageBook.Default)) warning = null;
                    confirm = false;
                }
                if (M3Widgets.Button("keep", "Keep saved data")) confirm = false;
            }
            return;
        }
        if (edit != null) Editor();
        else if (editingBook != null) Metadata();
        else if (sharing) Share();
        else if (preview) Preview();
        else Browse();
        if (message != "") Wrapped(message);
    }

    internal void SelectSection(int next)
    {
        // SegmentedButtons returns -1 on frames without a new selection.
        if (next < 0 || next >= Sections.Length || next == section) return;
        section = next;
        ResetFilters();
    }

    private void Browse()
    {
        SelectSection(M3Widgets.SegmentedButtons("language-tabs", Sections, section, Width));
        bool local = ShowingDictionary;
        ImGui.TextWrapped(local
            ? "Exact incoming messages bypass the API. Original lines can still supply later chat context."
            : "Matching terms and guidance may go to OpenAI. Keep private information out of entries.");
        ImGui.TextDisabled("Changes save immediately and reset the translation session.");
        if (M3Widgets.SearchField("find", selected == null && !local ? "Search the entire library" :
            "Search terms, aliases, meanings and context", ref query, Width, 256)) visible = null;
        if (!local && selected != null && Draft.Booklets.TryGetValue(selected, out var current))
        {
            BookActions(current);
            if (selected == null) return;
        }
        if (local || selected != null)
        {
            if (M3Widgets.Button("add", "Add entry", M3ButtonStyle.Filled))
                Start(new(Booklet.NewId(), "", "", Kind: local ? RuleKind.Japanese : RuleKind.Term,
                    BookletId: local ? null : selected));
            if (!local)
            {
                Beside(240);
                if (M3Widgets.Button("merge-book", "Merge into this booklet…")) BeginShare(null);
            }
        }
        else
        {
            if (M3Widgets.Button("new", "New booklet", M3ButtonStyle.Filled)) EditBook(new(Booklet.NewId(), "", ""));
            Beside(220);
            if (M3Widgets.Button("import", "Import")) BeginShare(null);
        }
        Beside(310);
        if (M3Widgets.Button("filter", filters ? "Hide filters" : "Filters"))
        {
            filters = !filters;
            if (!filters) ClearFilters();
        }
        Beside(490);
        if (M3Widgets.Button("test", "Context preview")) { preview = true; message = ""; }
        if (filters)
        {
            if (M3Widgets.RowCombo("Entry origin", ref origin, Origins)) visible = null;
            if (M3Widgets.RowCombo("Encounter", ref encounter, Filters)) visible = null;
            if (local)
            {
                if (M3Widgets.RowCombo("Channel", ref scope, ["All channels", .. Scopes])) visible = null;
            }
            else
            {
                if (M3Widgets.RowCombo("Booklet", ref state, ["All", "Enabled", "Disabled"])) visible = null;
                if (M3Widgets.RowCombo("Booklet origin", ref bookOrigin, Origins)) visible = null;
                if (M3Widgets.TextField("category", "Category", ref category, Width, 48)) visible = null;
            }
        }
        if (!local && selected == null && query.Length == 0 && !filters)
        {
            Overview();
            return;
        }
        visible ??= local ? Filter(Draft, true, query, origin, encounter, scope) :
            Filter(Draft, false, query, origin, encounter, 0).Where(r =>
            {
                var b = Draft.Booklets[r.BookId];
                return (selected == null || b.Id == selected) && (state == 0 || b.Enabled == (state == 1)) &&
                    (bookOrigin == 0 || bookOrigin == (int)Draft.BookletOrigin(b) + 1) &&
                    (category == "" || b.Category.Contains(category, StringComparison.OrdinalIgnoreCase));
            }).ToArray();
        ImGui.TextDisabled($"{visible.Length:N0} entries");
        Table(visible);
        if (!local) return;
        if (!confirm)
        {
            if (M3Widgets.Button("restore-all", "Restore dictionary defaults…", M3ButtonStyle.Text)) confirm = true;
        }
        else
        {
            ImGui.TextWrapped("Reset modified defaults? Custom dictionary entries will be kept.");
            if (M3Widgets.Button("restore", "Restore defaults", M3ButtonStyle.Danger))
            {
                Rebuild(book => book.WithRules(book.Rules.Select(r =>
                    r.Local && LanguageDefaults.All.TryGetValue(r.Id, out var d) ? d : r)));
                confirm = false;
            }
            Beside(300);
            if (M3Widgets.Button("no", "Keep edits")) confirm = false;
        }
    }

    internal static LanguageRule[] Filter(LanguageBook book, bool local, string query, int origin, int encounter, int scope)
    {
        if (!local)
            return book.Search(query).Where(r => (origin == 0 || origin == (int)r.Origin + 1) &&
                (encounter == 0 || book.ScopeOf(r).Equals(encounter == 1 ? "" : Duties[encounter - 1],
                    StringComparison.OrdinalIgnoreCase))).ToArray();
        if (!query.IsNormalized(NormalizationForm.FormKC)) query = query.Normalize(NormalizationForm.FormKC);
        return book.Rules.Where(r => r.Local == local && (origin == 0 || origin == (int)r.Origin + 1) &&
            (encounter == 0 || encounter == (int)r.Encounter + 1) && (scope == 0 || scope == ((int?)r.Channel ?? -1) + 2) &&
            (query.Length == 0 || r.Keys.Normalize(NormalizationForm.FormKC).Contains(query, StringComparison.OrdinalIgnoreCase) ||
             r.Meaning.Normalize(NormalizationForm.FormKC).Contains(query, StringComparison.OrdinalIgnoreCase) ||
             r.Plural?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)).ToArray();
    }

    private static void Cell(string text)
    {
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(text);
        if (ImGui.IsItemHovered())
        {
            ImGui.BeginTooltip();
            ImGui.PushTextWrapPos(380 * Scale);
            ImGui.TextUnformatted(text);
            ImGui.PopTextWrapPos();
            ImGui.EndTooltip();
        }
    }

    private void Table(LanguageRule[] rows)
    {
        bool wide = Width > 530 * Scale;
        using var style = M3Table.PushStyle();
        float height = Math.Clamp(ImGui.GetContentRegionAvail().Y - 145 * Scale, 145 * Scale, 480 * Scale);
        if (!ImGui.BeginTable("entries", wide ? 6 : 4, ImGuiTableFlags.ScrollY | ImGuiTableFlags.RowBg |
            ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp, new Vector2(0, height))) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("On", ImGuiTableColumnFlags.WidthFixed, 33 * Scale);
        ImGui.TableSetupColumn("Source", ImGuiTableColumnFlags.WidthStretch, 1.0f);
        ImGui.TableSetupColumn(ShowingDictionary ? "Translation" : "Meaning", ImGuiTableColumnFlags.WidthStretch, 1.3f);
        if (wide)
        {
            ImGui.TableSetupColumn(ShowingDictionary ? "Scope" : "Booklet", ImGuiTableColumnFlags.WidthFixed, 112 * Scale);
            ImGui.TableSetupColumn("Origin", ImGuiTableColumnFlags.WidthFixed, 72 * Scale);
        }
        ImGui.TableSetupColumn("Edit", ImGuiTableColumnFlags.WidthFixed, 62 * Scale);
        ImGui.TableHeadersRow();
        var clipper = ImGui.ImGuiListClipper();
        try
        {
            clipper.Begin(rows.Length);
            while (clipper.Step())
                for (int i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
                {
                    var r = rows[i];
                    ImGui.PushID(r.Id);
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    bool on = r.Enabled;
                    if (M3Widgets.Checkbox("enabled", ref on)) Apply(r with { Enabled = on });
                    string context = r.Encounter == Encounter.Any ? "" : r.Encounter.ToString();
                    if (r.Channel is { } c) context = (c.Label() + " " + context).TrimEnd();
                    if (context == "") context = r.Local ? "Chat" : "General";
                    string from = Origins[(int)r.Origin + 1];
                    if (!r.Local)
                    {
                        var b = Draft.Booklets[r.BookId];
                        context = $"{(b.Enabled ? "On" : "Off")} · {b.Name}";
                    }
                    Cell(!wide && !r.Local ? $"{context} · {r.Keys}" : r.Keys);
                    Cell(r.Meaning + (r.Context.Length == 0 ? "" : " · " + r.Context));
                    if (wide) { Cell(context); Cell(from); }
                    else if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{context} · {from}");
                    ImGui.TableNextColumn();
                    if (M3Widgets.Button("edit", "Edit", M3ButtonStyle.Text)) Start(r);
                    ImGui.PopID();
                }
            clipper.End();
        }
        finally { clipper.Destroy(); ImGui.EndTable(); }
    }

    private void Editor()
    {
        var r = edit!;
        using var card = M3Card.Begin("entry", r.Local ? "Local dictionary entry" : "Glossary entry",
            Dalamud.Interface.FontAwesomeIcon.Book);
        bool pattern = r.Kind == RuleKind.Food;
        bool user = r.Origin == Origin.Custom;
        M3Widgets.RowSwitch("Enabled", ref editEnabled, Origins[(int)r.Origin + 1]);
        if (pattern) ImGui.TextWrapped("Food question pattern · もう1飯いけますか？ through 9 buffs. Keep {n} in each translation.");
        else if (r.Local) M3Widgets.TextField("forms", "Whole message", ref keys, Width, 1500, "Separate up to 8 forms with |.");
        else
        {
            Wrapped(Draft.Booklets[r.BookId].Name + " · Separate aliases with |. Either language can be left blank.");
            M3Widgets.TextField("english", "English term | aliases", ref english, Width, 520);
            M3Widgets.TextField("japanese", "Japanese term | aliases", ref japanese, Width, 520);
        }
        M3Widgets.TextField("meaning", pattern ? "Singular" : r.Local ? "Translation" : "Meaning", ref meaning, Width,
            r.Local ? 1500 : 160);
        if (pattern) M3Widgets.TextField("plural", "Plural", ref plural, Width, 1500);
        if (r.Kind == RuleKind.Legacy) ImGui.TextWrapped("This built-in also allows trailing periods or exclamation marks.");
        if (r.Local)
        {
            M3Widgets.RowCombo("Language", ref editPair, Pairs, enabled: user);
            M3Widgets.RowCombo("Channel", ref editChannel, Scopes, "Any chat excludes Party Finder.");
        }
        else
        {
            M3Widgets.TextField("context", "Context (optional)", ref contextText, Width, 240);
            M3Widgets.RowSwitch("Distinctive mechanic", ref distinctive, "A match can identify the associated encounter.");
        }
        M3Widgets.RowCombo("Encounter", ref editEncounter, Duties);
        var candidate = r with
        {
            Keys = keys.Trim(), Meaning = meaning.Trim(), Enabled = editEnabled,
            Encounter = (Encounter)editEncounter, Channel = editChannel == 0 ? null : (ChatChannel)(editChannel - 1),
            Kind = user && r.Local ? editPair == 0 ? RuleKind.Japanese : RuleKind.English : r.Kind,
            Plural = pattern ? plural.Trim() : null
        };
        if (!r.Local)
        {
            var old = r.Forms();
            if (english != string.Join('|', old.English) || japanese != string.Join('|', old.Japanese))
            {
                string[] en = string.IsNullOrWhiteSpace(english) ? [] : english.Split('|', StringSplitOptions.TrimEntries);
                string[] jp = string.IsNullOrWhiteSpace(japanese) ? [] : japanese.Split('|', StringSplitOptions.TrimEntries);
                candidate = candidate with { Keys = string.Join('|', en.Concat(jp)), EnglishCount = en.Length };
            }
            candidate = candidate with { Context = contextText.Trim(), Distinctive = distinctive };
            if (Warnings(candidate)) return;
            if (r.Encounter == Encounter.Any && Draft.Booklets[r.BookId].Encounter.Length > 0)
                Wrapped("Booklet encounter · " + Draft.Booklets[r.BookId].Encounter);
        }
        if (LanguageDefaults.All.TryGetValue(r.Id, out var factory))
            Wrapped($"Default · {factory.Keys} → {factory.Meaning}");
        if (M3Widgets.Button("apply", "Save entry", M3ButtonStyle.Filled)) Apply(candidate, () => edit = null);
        Beside(260);
        if (M3Widgets.Button("dismiss", "Cancel edit")) { edit = null; message = ""; }
        if (Draft.Rules.Any(x => x.Id == r.Id) && M3Widgets.Button("revert", user ? "Delete entry" :
            "Restore default", user ? M3ButtonStyle.Danger : M3ButtonStyle.Text)) Restore(r, () => edit = null);
    }

    private static void Wrapped(string text)
    {
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
    }

    private void Preview()
    {
        if (M3Widgets.Button("back", "Back to entries", M3ButtonStyle.Text)) preview = false;
        ImGui.TextWrapped("Offline preview · Assumes live channel and language filters passed. Uses the library without history, cache, recording or API calls.");
        bool refresh = M3Widgets.RowCombo("Route", ref route, Routes);
        if (route == 0)
        {
            refresh |= M3Widgets.RowCombo("Language", ref pair, Pairs);
            refresh |= M3Widgets.RowCombo("Channel", ref channel, ChatChannels);
        }
        refresh |= M3Widgets.RowCombo("Encounter", ref simulated, Duties, "Any detects an encounter from the pasted text.");
        M3Widgets.TextField("sample", "Paste one message", ref sample, Width, 1500);
        if (sample.Length == 0) { lastPreview = ""; return; }
        if (refresh || lastPreview != sample)
        {
            details.Clear();
            lastPreview = sample;
            previewError = "";
            if (sample.Length > (route == 1 ? 1500 : 1000) ||
                !(route == 1 ? ChatText.IsSafeOutgoing(sample) : ChatText.IsSafeLocal(sample)))
                previewError = "Unsafe or oversized source.";
            else
            {
                var destination = route == 2 ? ChatChannel.PartyFinder : route == 1 ? ChatChannel.Party : (ChatChannel)channel;
                string source = route != 0 || destination == ChatChannel.PartyFinder ? "auto" : pair == 0 ? "Japanese" : "English";
                string target = route == 1 || route == 0 && pair == 1 ? "Japanese" : "English";
                normalized = sample.Normalize(NormalizationForm.FormKC);
                result = Draft.Select(normalized, destination, route == 1 ? Direction.Outgoing : Direction.Incoming,
                    source, target, [], (Encounter)simulated, details);
                if (result.Local != null)
                    previewError = TranslationChecks.CheckLocal(sample, result.Local, destination, target, out output) ?? "";
            }
        }
        if (previewError.Length != 0) { ImGui.TextWrapped(previewError); return; }
        if (result == null) return;
        Wrapped($"Encounter · {(result.Scope is { Length: > 0 } ? result.Scope : result.Encounter == Encounter.Any ? "Unconfirmed" : result.Encounter)}");
        Wrapped(result.Local != null ? $"Local · {result.LocalOrigin} · {output}" : "No local translation. Normal cache and API path.");
        ImGui.TextWrapped("Protected numbers and roles · " + string.Join(" ", RaidLanguage.Tokens(normalized)));
        int bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(result.Hints).Length - 2;
        ImGui.TextWrapped($"Final API hints · {result.Hints.Length} · {bytes} additional JSON bytes");
        foreach (var hint in result.Hints) Wrapped("• " + hint);
        ImGui.TextWrapped("Matches in normalized text");
        foreach (var d in details.Take(100))
        {
            if (d.Reason is "Selected" or "Local match")
                ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.CheckMark));
            string from = d.Rule.Local ? "Dictionary" : Draft.Booklets[d.Rule.BookId].Name;
            Wrapped($"{d.Start + 1}   {from} · {d.Text}  ·  {d.Reason}  ·  {d.Rule.Meaning} {d.Rule.Context}");
            if (d.Reason is "Selected" or "Local match") ImGui.PopStyleColor();
        }
        if (details.Count > 100) ImGui.TextDisabled("First 100 matches shown.");
    }
}

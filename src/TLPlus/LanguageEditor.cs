using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using RebornMaterial;
using TLPlus.Core;

namespace TLPlus;

// Draft state belongs to a single settings opening. No game, API, recording or
// live engine references. Only the main settings Save handler persists the draft.
internal sealed class LanguageEditor
{
    private static readonly M3Segment[] Sections = [new("Translation Glossary"), new("Local Dictionary")];
    private static readonly string[] Origins = ["All origins", "Built-in", "Modified", "Custom"];
    private static readonly string[] Duties = Enum.GetNames<Encounter>();
    private static readonly string[] Filters = ["All encounters", "General", .. Duties.Skip(1)];
    private static readonly string[] Channels = Enum.GetValues<ChatChannel>().Select(c => c.Label()).ToArray();
    private static readonly string[] ChatChannels = Channels[..^1];
    private static readonly string[] Scopes = ["Any chat", .. Channels];
    private static readonly string[] Pairs = ["Japanese → English", "English → Japanese"];
    private static readonly string[] Routes = ["Incoming", "Outgoing /tl", "Party Finder"];
    private readonly string? original;
    private string? warning;
    private string message = "", query = "";
    private int section, origin, encounter, scope;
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
    internal bool Editing => edit != null;

    internal LanguageEditor(string? saved)
    {
        original = saved;
        Draft = LanguageStorage.Load(saved, out warning);
    }

    // The active book is immutable. Share it until a draft edit creates a new snapshot.
    internal LanguageEditor(string? saved, LanguageBook current, string? loadWarning)
    {
        original = saved;
        Draft = current;
        warning = loadWarning;
    }

    internal string? Save() => dirty ? LanguageStorage.Save(Draft) : original;

    private bool Replace(IEnumerable<LanguageRule> rules)
    {
        try
        {
            Draft = new LanguageBook(rules);
            dirty = true;
            visible = null;
            lastPreview = "";
            message = "";
            return true;
        }
        catch (InvalidDataException e) { message = e.Message; }
        catch (ArgumentException) { message = "Invalid text. Check the source and translation."; }
        return false;
    }

    internal bool Apply(LanguageRule row) => Replace(Draft.Rules.Any(r => r.Id == row.Id)
        ? Draft.Rules.Select(r => r.Id == row.Id ? row : r) : Draft.Rules.Append(row));

    internal bool Restore(LanguageRule row) => LanguageDefaults.All.TryGetValue(row.Id, out var factory)
        ? Apply(factory) : Replace(Draft.Rules.Where(r => r.Id != row.Id));

    private void Start(LanguageRule r)
    {
        edit = r;
        keys = r.Keys;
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
        if (warning != null)
        {
            ImGui.TextWrapped(warning);
            if (!confirm)
                confirm = M3Widgets.Button("recover", "Reset language data…");
            else
            {
                if (M3Widgets.Button("reset", "Discard unreadable data on Save", M3ButtonStyle.Danger))
                {
                    warning = null;
                    dirty = true;
                    confirm = false;
                }
                if (M3Widgets.Button("keep", "Keep saved data")) confirm = false;
            }
            return;
        }
        if (edit != null) Editor();
        else if (preview) Preview();
        else Browse();
        if (message != "") ImGui.TextWrapped(message);
        if (dirty) ImGui.TextWrapped("Unsaved language changes. Save resets the session and cancels pending translations.");
    }

    private void Browse()
    {
        int next = M3Widgets.SegmentedButtons("language-tabs", Sections, section, Width);
        if (next != section)
        {
            section = next;
            visible = null;
            scope = 0;
            confirm = false;
            message = "";
        }
        bool local = section == 1;
        ImGui.TextWrapped(local
            ? "Whole incoming messages only. Matches use no API calls. Original lines can still supply later chat context."
            : "Shared by all modes including /tl. Matching terms and meanings may be sent to OpenAI. Keep personal details out.");
        if (M3Widgets.SearchField("find", "Search source, aliases or meaning", ref query, Width, 256)) visible = null;
        if (M3Widgets.Button("add", "Add", M3ButtonStyle.Filled))
            Start(new(Guid.NewGuid().ToString("N"), "", "", Kind: local ? RuleKind.Japanese : RuleKind.Term));
        ImGui.SameLine();
        if (M3Widgets.Button("filter", filters ? "Hide filters" : "Filters")) filters = !filters;
        Beside(340);
        if (M3Widgets.Button("test", "Test message")) { preview = true; message = ""; }
        if (filters)
        {
            if (M3Widgets.RowCombo("Origin", ref origin, Origins)) visible = null;
            if (M3Widgets.RowCombo("Encounter", ref encounter, Filters)) visible = null;
            if (local && M3Widgets.RowCombo("Channel", ref scope, ["All channels", .. Scopes])) visible = null;
        }
        visible ??= Filter(Draft, local, query, origin, encounter, scope);
        ImGui.TextDisabled($"{visible.Length:N0} entries");
        Table(visible);
        if (!confirm)
        {
            if (M3Widgets.Button("restore-all", "Restore built-ins…", M3ButtonStyle.Text)) confirm = true;
        }
        else
        {
            int count = Draft.Rules.Count(r => r.Local == local && r.Origin == Origin.Modified);
            ImGui.TextWrapped($"Reset {count} modified defaults on this tab? Custom entries will be kept.");
            if (M3Widgets.Button("restore", "Restore defaults", M3ButtonStyle.Danger))
            {
                Replace(Draft.Rules.Select(r => r.Local == local && LanguageDefaults.All.TryGetValue(r.Id, out var d) ? d : r));
                confirm = false;
            }
            ImGui.SameLine();
            if (M3Widgets.Button("no", "Keep edits")) confirm = false;
        }
    }

    internal static LanguageRule[] Filter(LanguageBook book, bool local, string query, int origin, int encounter, int scope)
    {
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
        bool wide = Width > 490 * Scale;
        using var style = M3Table.PushStyle();
        float height = Math.Clamp(ImGui.GetContentRegionAvail().Y - 145 * Scale, 145 * Scale, 480 * Scale);
        if (!ImGui.BeginTable("entries", wide ? 6 : 4, ImGuiTableFlags.ScrollY | ImGuiTableFlags.RowBg |
            ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp, new Vector2(0, height))) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("On", ImGuiTableColumnFlags.WidthFixed, 33 * Scale);
        ImGui.TableSetupColumn("Source", ImGuiTableColumnFlags.WidthStretch, 1.0f);
        ImGui.TableSetupColumn(section == 0 ? "Meaning" : "Translation", ImGuiTableColumnFlags.WidthStretch, 1.3f);
        if (wide)
        {
            ImGui.TableSetupColumn("Scope", ImGuiTableColumnFlags.WidthFixed, 78 * Scale);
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
                    Cell(r.Keys);
                    Cell(r.Meaning);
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
        else M3Widgets.TextField("forms", r.Local ? "Whole message" : "Source term and aliases", ref keys, Width,
            r.Local ? 1500 : 520, "Separate up to 8 forms with |. Only these forms trigger a match.");
        M3Widgets.TextField("meaning", pattern ? "Singular" : r.Local ? "Translation" : "Meaning", ref meaning, Width,
            r.Local ? 1500 : 160);
        if (pattern) M3Widgets.TextField("plural", "Plural", ref plural, Width, 1500);
        if (r.Kind == RuleKind.Legacy) ImGui.TextWrapped("This built-in also allows trailing periods or exclamation marks.");
        if (r.Local)
        {
            M3Widgets.RowCombo("Language", ref editPair, Pairs, enabled: user);
            M3Widgets.RowCombo("Channel", ref editChannel, Scopes, "Any chat excludes Party Finder.");
        }
        else ImGui.TextWrapped("Used as reference data across all modes. Adding an English alias also matches that spelling.");
        M3Widgets.RowCombo("Encounter", ref editEncounter, Duties);
        if (LanguageDefaults.All.TryGetValue(r.Id, out var factory))
            Wrapped($"Default · {factory.Keys} → {factory.Meaning}");
        if (M3Widgets.Button("apply", "Apply to draft", M3ButtonStyle.Filled))
        {
            if (Apply(r with
            {
                Keys = keys.Trim(), Meaning = meaning.Trim(), Enabled = editEnabled,
                Encounter = (Encounter)editEncounter, Channel = editChannel == 0 ? null : (ChatChannel)(editChannel - 1),
                Kind = user && r.Local ? editPair == 0 ? RuleKind.Japanese : RuleKind.English : r.Kind,
                Plural = pattern ? plural.Trim() : null
            })) edit = null;
        }
        Beside(260);
        if (M3Widgets.Button("dismiss", "Cancel edit")) { edit = null; message = ""; }
        if (Draft.Rules.Any(x => x.Id == r.Id) && M3Widgets.Button("revert", user ? "Delete from draft" :
            "Restore default", user ? M3ButtonStyle.Danger : M3ButtonStyle.Text) && Restore(r)) edit = null;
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
        ImGui.TextWrapped("Offline preview · Assumes live channel and language filters passed. Uses this draft without history, cache, recording or API calls.");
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
        ImGui.TextWrapped($"Encounter · {(result.Encounter == Encounter.Any ? "Unconfirmed" : result.Encounter)}");
        Wrapped(result.Local != null ? $"Local · {result.LocalOrigin} · {output}" : "No local translation. Normal cache and API path.");
        ImGui.TextWrapped("Protected numbers and roles · " + string.Join(" ", RaidLanguage.Tokens(normalized)));
        ImGui.TextWrapped($"Final API hints · {result.Hints.Length}");
        foreach (var hint in result.Hints) Wrapped("• " + hint);
        ImGui.TextWrapped("Matches in normalized text");
        foreach (var d in details.Take(100))
        {
            if (d.Reason is "Selected" or "Local match")
                ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.CheckMark));
            Wrapped($"{d.Start + 1}   {d.Text}  ·  {d.Reason}  ·  {d.Rule.Meaning}");
            if (d.Reason is "Selected" or "Local match") ImGui.PopStyleColor();
        }
        if (details.Count > 100) ImGui.TextDisabled("First 100 matches shown.");
    }
}

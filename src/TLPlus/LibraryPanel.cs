using Dalamud.Bindings.ImGui;
using RebornMaterial;
using TLPlus.Core;

namespace TLPlus;

internal sealed partial class LanguageEditor
{
    private string? selected;
    private int state, bookOrigin;
    private string category = "";
    private IGrouping<string, Booklet>[]? overview;
    private Booklet? editingBook;
    private string name = "", shorthand = "", description = "", author = "", version = "", group = "", association = "";

    private void ClearFilters()
    {
        origin = encounter = scope = state = bookOrigin = 0;
        category = "";
        visible = null;
    }

    private void ResetFilters()
    {
        filters = confirm = preview = false;
        query = message = "";
        ClearFilters();
    }

    internal void ShowLibrary()
    {
        if (Editing) return;
        section = 0;
        selected = null;
        ResetFilters();
    }

    private void Overview()
    {
        if (M3Widgets.Button("all-on", "Enable all")) Change(() => Draft.Toggle(true));
        Beside(240);
        if (M3Widgets.Button("all-off", "Disable all")) Change(() => Draft.Toggle(false));
        Beside(380);
        ImGui.TextDisabled($"{Draft.Booklets.Values.Count(b => b.Enabled)} / {Draft.Booklets.Count} enabled");
        overview ??= Draft.Booklets.Values
            .OrderBy(b => b.Category switch { "General" => 0, "Ultimates" => 1, "Custom" => 2, _ => 3 })
            .ThenBy(b => b.Category).ThenBy(b => b.BuiltIn ? Array.FindIndex(Booklet.Defaults, d => d.Id == b.Id) : 100)
            .ThenBy(b => b.Name).GroupBy(b => b.Category).ToArray();
        foreach (var grouping in overview)
        {
            ImGui.Separator();
            Wrapped(grouping.Key);
            foreach (var b in grouping)
            {
                ImGui.PushID(b.Id);
                bool enabled = b.Enabled;
                if (M3Widgets.Checkbox("active", ref enabled))
                    Change(() => Draft.Toggle(enabled, new HashSet<string> { b.Id }));
                ImGui.SameLine();
                if (M3Widgets.Button("open", "Open", M3ButtonStyle.Text))
                {
                    selected = b.Id;
                    ResetFilters();
                }
                ImGui.SameLine();
                Wrapped($"{b.Name}  ·  {Draft.Count(b.Id)} entries  ·  {Origins[(int)Draft.BookletOrigin(b) + 1]}");
                ImGui.PopID();
            }
        }
    }

    private void BookActions(Booklet b)
    {
        if (M3Widgets.Button("back", "All booklets", M3ButtonStyle.Text)) { ShowLibrary(); return; }
        Beside(260);
        bool enabled = b.Enabled;
        if (M3Widgets.Checkbox("book-on", ref enabled))
            Change(() => Draft.Toggle(enabled, new HashSet<string> { b.Id }));
        ImGui.SameLine();
        Wrapped($"{b.Name}  ·  {b.Shorthand}  ·  {Draft.Count(b.Id)} entries");
        if (b.Description != "") Wrapped(b.Description);
        if (M3Widgets.Button("metadata", "Edit booklet")) EditBook(b);
        Beside(240);
        if (M3Widgets.Button("duplicate", "Duplicate"))
        {
            string copyId = Booklet.NewId();
            Rebuild(book => BookletFile.From(book, b.Id).Apply(book, ImportMode.Copy, copyId), () =>
            {
                selected = copyId;
                ResetFilters();
                message = "Created a disabled copy. Edit its name and shorthand before enabling it.";
            });
        }
        Beside(335);
        if (M3Widgets.Button("export", "Export")) BeginShare(b.Id);
        Beside(470);
        if (M3Widgets.Button("remove", b.BuiltIn ? "Restore…" : "Delete…", M3ButtonStyle.Text)) confirm = true;
        if (confirm)
        {
            Wrapped(b.BuiltIn ? "Restore defaults and remove all changes and added entries in this booklet?" :
                "Permanently delete this booklet and its entries?");
            if (M3Widgets.Button("yes", b.BuiltIn ? "Restore defaults" : "Delete booklet", M3ButtonStyle.Danger))
                Rebuild(book => b.BuiltIn ? book.RestoreBooklet(b.Id) : book.Remove(b.Id), ShowLibrary);
            Beside(275);
            if (M3Widgets.Button("no", "Cancel")) confirm = false;
        }
        ImGui.Separator();
    }

    private void EditBook(Booklet b)
    {
        editingBook = b;
        name = b.Name;
        shorthand = b.Shorthand;
        group = b.Category;
        description = b.Description;
        author = b.Author;
        version = b.Version;
        association = b.Encounter;
        message = "";
    }

    private void Metadata()
    {
        var b = editingBook!;
        using var card = M3Card.Begin("book", Draft.Booklets.ContainsKey(b.Id) ? "Edit booklet" : "New booklet",
            Dalamud.Interface.FontAwesomeIcon.Book);
        M3Widgets.TextField("name", "Display name", ref name, Width, 64);
        M3Widgets.TextField("short", "Command shorthand", ref shorthand, Width, 32);
        M3Widgets.TextField("category", "Category", ref group, Width, 48);
        M3Widgets.TextField("description", "Description", ref description, Width, 320);
        M3Widgets.TextField("author", "Author", ref author, Width, 64);
        M3Widgets.TextField("version", "Version", ref version, Width, 32);
        M3Widgets.TextField("association", "Encounter (optional)", ref association, Width, 64,
            "Use a duty abbreviation or a new encounter name. Leave blank for general terms.");
        if (M3Widgets.Button("save-book", "Save booklet", M3ButtonStyle.Filled))
        {
            var next = b with
            {
                Name = name.Trim(), Shorthand = shorthand.Trim(), Category = group.Trim(), Description = description.Trim(),
                Author = author.Trim(), Version = version.Trim(), Encounter = GlossaryText.Normalize(association),
                Enabled = Draft.Booklets.TryGetValue(b.Id, out var current) ? current.Enabled : b.Enabled
            };
            Rebuild(book => book.Put(next), () =>
            {
                selected = b.Id;
                editingBook = null;
                ResetFilters();
            });
        }
        Beside(265);
        if (M3Widgets.Button("cancel-book", "Cancel")) { editingBook = null; message = ""; }
    }

    private bool Warnings(LanguageRule candidate)
    {
        if (candidate != checkedEntry)
        {
            checkedEntry = candidate;
            overlaps = Draft.Overlaps(candidate).ToArray();
        }
        if (overlaps.Length == 0) return false;
        ImGui.Separator();
        ImGui.TextWrapped($"{overlaps.Length} matching entries. You can still save this definition.");
        foreach (var hit in overlaps.Take(8))
        {
            var r = hit.Rule;
            var b = Draft.Booklets[r.BookId];
            string reason = hit.Kind switch
            {
                OverlapKind.Identical => "Identical",
                OverlapKind.Conflict => "Potential conflict",
                _ => "Shared terminology"
            };
            Wrapped($"{reason} · {b.Name} ({(b.Enabled ? "enabled" : "disabled")}) · {r.Keys} → {r.Meaning} {r.Context}");
            if (M3Widgets.Button("jump-" + r.Id, "Discard edit and open match", M3ButtonStyle.Text))
            {
                selected = b.Id;
                ResetFilters();
                Start(r);
                return true;
            }
        }
        if (overlaps.Length > 8) ImGui.TextDisabled("First 8 shown. Use library search to see more.");
        return false;
    }

    private bool sharing;
    private Booklet[]? destinations;
    private string[] destinationLabels = [];
    private int destination;
    private bool includeShared;
    private Task<BookletFile.MergePlan>? mergePreview;
    private string? exportId;
    private string path = "";
    private BookletFile? incoming;
    private (int Overlapping, int Conflicts) review;
    private Task<(BookletFile? File, int Overlapping, int Conflicts, string Status)>? pending;

    private void BeginShare(string? id)
    {
        exportId = id;
        destinations = null;
        mergePreview = null;
        incoming = null;
        sharing = true;
        confirm = false;
        path = message = "";
    }

    private void Inspect(Func<BookletFile> read)
    {
        var snapshot = Draft;
        pending = Task.Run(() =>
        {
            var file = read();
            var counts = file.Review(snapshot);
            return ((BookletFile?)file, counts.Overlapping, counts.Conflicts, "");
        });
    }

    private void Import(ImportMode mode)
    {
        var file = incoming!;
        string id = mode == ImportMode.Copy ? Booklet.NewId() : file.Booklet.Id;
        Rebuild(book => file.Apply(book, mode, id), () =>
        {
            selected = id;
            sharing = false;
            ResetFilters();
            message = mode == ImportMode.Copy ? "Imported as a disabled copy." : "Imported booklet.";
        }, file.Entries.Length > 250);
    }

    private void BeginMerge()
    {
        confirm = includeShared = false;
        destinations = Draft.Booklets.Values.OrderBy(b => b.Name).ToArray();
        destinationLabels = ["Choose a booklet", .. destinations.Select(b =>
            $"{b.Name} ({b.Shorthand}) · {b.Id[..Math.Min(b.Id.Length, 8)]}".Replace('#', '＃'))];
        destination = Array.FindIndex(destinations, b => b.Id == selected) + 1;
        ReviewMerge();
    }

    private void ReviewMerge()
    {
        var file = incoming!;
        var snapshot = Draft;
        var shared = includeShared;
        message = "";
        if (destination == 0) { mergePreview = null; return; }
        var id = destinations![destination - 1].Id;
        mergePreview = Task.Run(() => file.PlanMerge(snapshot, id, shared));
    }

    private void Merge()
    {
        if (M3Widgets.Button("other-import", "Other import options", M3ButtonStyle.Text))
        {
            destinations = null;
            mergePreview = null;
            message = "";
            return;
        }
        if (M3Widgets.RowCombo("Merge into", ref destination, destinationLabels))
        {
            includeShared = false;
            ReviewMerge();
        }
        if (mergePreview == null) return;
        if (!mergePreview.IsCompleted) { ImGui.TextDisabled("Checking destination…"); return; }
        if (!mergePreview.IsCompletedSuccessfully)
        {
            _ = mergePreview.Exception;
            ImGui.TextWrapped("Cannot prepare this merge. Check the file and destination.");
            return;
        }
        var plan = mergePreview.Result;
        if (plan.Snapshot != Draft) { ReviewMerge(); return; }
        var target = plan.Target;
        Wrapped($"{target.Name} · {(target.Enabled ? "enabled" : "disabled")} · {Draft.Count(target.Id)} existing entries");
        Wrapped($"{plan.Additions.Length} to add · {plan.Duplicates} duplicate definitions or matching IDs skipped");
        if (plan.Shared > 0 && M3Widgets.RowSwitch($"Include entries with shared terms ({plan.Shared})", ref includeShared,
            "Different definitions for the same term may conflict. Leave off to skip them."))
        {
            ReviewMerge();
            return;
        }
        if (plan.Additions.Length == 0) { ImGui.TextDisabled("No new entries to merge."); return; }
        ImGui.TextWrapped("Existing entries, booklet settings and metadata stay unchanged. New entries keep their switches and inherit the destination encounter unless individually scoped.");
        foreach (var row in plan.Additions.Take(3)) Wrapped($"• {row.Keys} → {row.Meaning}");
        if (M3Widgets.Button("merge-now", "Confirm merge", M3ButtonStyle.Filled)) ApplyMerge(plan);
    }

    internal bool ApplyMerge(BookletFile.MergePlan plan) =>
        plan.Additions.Length > 0 && Rebuild(plan.Apply, () =>
        {
            selected = plan.Target.Id;
            sharing = false;
            destinations = null;
            mergePreview = null;
            incoming = null;
            ResetFilters();
            message = $"Merged into {plan.Target.Name} · {plan.Additions.Length} added.";
        }, plan.Additions.Length > 250);

    private void Share()
    {
        if (pending != null)
        {
            if (!pending.IsCompleted) { ImGui.TextDisabled("Processing booklet…"); return; }
            try
            {
                var result = pending.GetAwaiter().GetResult();
                incoming = result.File;
                review = (result.Overlapping, result.Conflicts);
                message = result.Status;
                if (incoming != null && selected != null) BeginMerge();
            }
            catch (InvalidDataException e) { message = e.Message; }
            catch (Exception) { message = "Unable to read or write the file. Check the path and use a new filename for export."; }
            pending = null;
        }
        if (M3Widgets.Button("end", incoming == null ? "Back" : "Cancel import", M3ButtonStyle.Text))
        {
            sharing = confirm = false;
            destinations = null;
            mergePreview = null;
            incoming = null;
            message = "";
            return;
        }
        if (incoming != null)
        {
            var b = incoming.Booklet;
            Wrapped($"{b.Name} · {b.Category} · {b.Author} · v{b.Version} · {(b.Enabled ? "enabled" : "disabled")}");
            Wrapped(b.Description);
            Wrapped($"{incoming.Entries.Length} entries · {review.Overlapping} overlaps across the library · {review.Conflicts} potential conflicts");
            foreach (var entry in incoming.Entries.Take(3))
                Wrapped($"• {string.Join(" / ", entry.English.Concat(entry.Japanese))} → {entry.Meaning} {entry.Context}");
            if (incoming.Entries.Length > 3) ImGui.TextDisabled("First 3 entries shown.");
            ImGui.TextWrapped("Import only definitions you trust. Enabled matches can be sent to OpenAI.");
            if (destinations != null) { Merge(); return; }
            if (M3Widgets.Button("merge", "Merge into existing booklet…")) { BeginMerge(); return; }
            if (Draft.Booklets.TryGetValue(b.Id, out var existing))
            {
                Wrapped($"Same ID as {existing.Name} ({Draft.BookletOrigin(existing)}). Updating replaces its metadata and all {Draft.Count(b.Id)} entries, including local edits. Its current on/off state is kept.");
                if (!confirm)
                {
                    if (M3Widgets.Button("update", "Update existing…")) confirm = true;
                }
                else if (M3Widgets.Button("replace", "Confirm replacement", M3ButtonStyle.Danger))
                    Import(ImportMode.Replace);
            }
            else if (M3Widgets.Button("import-new", "Import new booklet", M3ButtonStyle.Filled)) Import(ImportMode.New);
            if (M3Widgets.Button("copy", "Import separate copy (disabled)")) Import(ImportMode.Copy);
            return;
        }
        if (exportId == null && selected != null) Wrapped($"Merge into {Draft.Booklets[selected].Name}");
        ImGui.TextWrapped(exportId == null ? "Preview a shared JSON booklet before importing." :
            "Export only this booklet’s metadata and entries. Files must use a new name.");
        M3Widgets.TextField("path", "Full local JSON file path", ref path, Width, 1024);
        try
        {
            string location = path.Trim();
            if (exportId == null)
            {
                if (M3Widgets.Button("file", "Preview file")) Inspect(() => BookletFile.Read(location));
                Beside(350);
                if (M3Widgets.Button("paste", "Preview clipboard"))
                {
                    string clipboard = ImGui.GetClipboardText();
                    Inspect(() => BookletFile.Parse(clipboard));
                }
            }
            else
            {
                if (M3Widgets.Button("file", "Export file"))
                {
                    var file = BookletFile.From(Draft, exportId);
                    pending = Task.Run(() =>
                    {
                        file.Write(location);
                        return ((BookletFile?)null, 0, 0, "Exported JSON file.");
                    });
                }
                Beside(350);
                if (M3Widgets.Button("clipboard", "Copy to clipboard"))
                {
                    ImGui.SetClipboardText(BookletFile.From(Draft, exportId).Json());
                    message = "Copied booklet JSON.";
                }
            }
        }
        catch (InvalidDataException e) { message = e.Message; }
        catch (Exception) { message = "Unable to access clipboard or file."; }
    }
}

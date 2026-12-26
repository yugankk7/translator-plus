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
    private int matchIndex, importIndex;
    private Task<MergePlan>? mergePreview;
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
        confirm = false;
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
        matchIndex = importIndex = 0;
        message = "";
        if (destination == 0) { mergePreview = null; return; }
        var id = destinations![destination - 1].Id;
        mergePreview = Task.Run(() => file.PlanMerge(snapshot, id));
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
            ReviewMerge();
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
        if (plan.Duplicates > 0) Wrapped($"Repeated definitions in file skipped · {plan.Duplicates}");
        if (plan.SharedAdditions.Length > 0)
        {
            bool include = plan.IncludeSharedAdditions;
            if (M3Widgets.RowSwitch($"Include additional new entries sharing terms ({plan.SharedAdditions.Length})",
                ref include, "These terms overlap other new entries in the file only."))
                plan.IncludeSharedAdditions = include;
        }
        if (plan.Matches.Length > 0)
        {
            ReviewMatches(plan);
            if (plan.Unresolved == 0 && plan.NewCount > 0)
            {
                ImGui.Separator();
                Wrapped($"New entries · showing {Math.Min(3, plan.NewCount)} of {plan.NewCount}");
                foreach (var row in plan.Additions.Concat(plan.SharedAdditions).Take(Math.Min(3, plan.NewCount)))
                    Wrapped($"• {row.Keys} → {row.Meaning}");
            }
        }
        ImGui.Separator();
        Wrapped($"{plan.NewCount} to add · {plan.Replacements} to replace · {plan.Unresolved} undecided");
        if (plan.Unresolved != 0)
        {
            ImGui.TextWrapped("Choose a version for every match before confirming.");
            return;
        }
        if (plan.NewCount + plan.Replacements == 0)
        {
            ImGui.TextDisabled("No changes to save.");
            if (M3Widgets.Button("finish-merge", "Done")) FinishMerge(plan);
            return;
        }
        ImGui.TextWrapped("Booklet settings stay unchanged. Imported entries keep their own switches.");
        if (M3Widgets.Button("merge-now", "Confirm merge", M3ButtonStyle.Filled)) ApplyMerge(plan);
    }

    private void ShowVersion(string title, LanguageRule row)
    {
        var (en, jp) = row.Forms();
        string scope = Draft.ScopeOf(row);
        if (scope == "") scope = "General";
        Wrapped($"{title} · {(row.Enabled ? "On" : "Off")} · {scope}" + (row.Distinctive ? " · Distinctive" : ""));
        if (en.Length != 0) Wrapped("EN  " + string.Join(" / ", en));
        if (jp.Length != 0) Wrapped("JP  " + string.Join(" / ", jp));
        Wrapped(row.Meaning);
        if (row.Context != "") Wrapped("Context · " + row.Context);
    }

    private void ReviewMatches(MergePlan plan)
    {
        void GoTo(int next)
        {
            matchIndex = next;
            importIndex = Math.Max(0, (plan.Choice(next) ?? 0) - 1);
        }

        ImGui.Separator();
        Wrapped($"{plan.Matches.Length - plan.Unresolved} of {plan.Matches.Length} matches decided");
        if (M3Widgets.Button("keep-all", "Keep current for all")) { plan.ChooseAll(false); GoTo(matchIndex); }
        Beside(370);
        if (M3Widgets.Button("import-all", "Use import for all")) { plan.ChooseAll(true); GoTo(matchIndex); }
        ImGui.TextWrapped("You can change individual choices before confirming.");
        if (plan.Matches.Length > 1)
        {
            if (M3Widgets.Button("prev-match", "Previous", M3ButtonStyle.Text))
                GoTo((matchIndex + plan.Matches.Length - 1) % plan.Matches.Length);
            ImGui.SameLine();
            if (M3Widgets.Button("next-match", "Next", M3ButtonStyle.Text))
                GoTo((matchIndex + 1) % plan.Matches.Length);
        }

        var match = plan.Matches[matchIndex];
        var choice = plan.Choice(matchIndex);
        string status = choice switch
        {
            null => "Undecided",
            0 => "Keep current",
            _ => match.Imports.Length > 1 ? $"Use import {choice}" : "Use import"
        };
        Wrapped($"Match {matchIndex + 1} of {plan.Matches.Length} · {status}");
        if (match.Imports.Length > 1)
        {
            ImGui.TextWrapped("Several imports match this entry. Use import for all selects the first version.");
            if (M3Widgets.Button("next-version", "Next imported version", M3ButtonStyle.Text))
                importIndex = (importIndex + 1) % match.Imports.Length;
        }
        var incomingVersion = match.Imports[importIndex];
        string importLabel = match.Imports.Length == 1 ? "Import" : $"Import {importIndex + 1} of {match.Imports.Length}";
        bool columns = Width > 490 * Scale && ImGui.BeginTable("compare", 2,
            ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.BordersInnerV);
        if (columns) ImGui.TableNextColumn();
        ShowVersion("Current", match.Current);
        if (columns) ImGui.TableNextColumn();
        else ImGui.Separator();
        ShowVersion(importLabel, incomingVersion);
        if (columns) ImGui.EndTable();
        if (match.Current == incomingVersion) ImGui.TextDisabled("These versions are identical.");

        int? pick = null;
        if (M3Widgets.Button("keep-one", "Keep current", choice == 0 ? M3ButtonStyle.Filled : M3ButtonStyle.Outlined))
            pick = 0;
        Beside(290);
        if (M3Widgets.Button("import-one", "Use import", choice == importIndex + 1 ? M3ButtonStyle.Filled : M3ButtonStyle.Outlined))
            pick = importIndex + 1;
        if (pick == null) return;
        plan.Choose(matchIndex, pick.Value);
        if (plan.Unresolved == 0) return;
        int next = matchIndex;
        do { next = (next + 1) % plan.Matches.Length; } while (plan.Choice(next) != null);
        GoTo(next);
    }

    private void FinishMerge(MergePlan plan)
    {
        selected = plan.Target.Id;
        sharing = false;
        destinations = null;
        mergePreview = null;
        incoming = null;
        ResetFilters();
        message = $"{plan.Target.Name} · {plan.NewCount} added · {plan.Replacements} replaced.";
    }

    internal bool ApplyMerge(MergePlan plan) =>
        plan.Unresolved == 0 && plan.NewCount + plan.Replacements > 0 &&
        Rebuild(plan.Apply, () => FinishMerge(plan), plan.NewCount + plan.Replacements > 250);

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
            if (mergePreview is not { IsCompletedSuccessfully: true, Result.Matches.Length: > 0 })
            {
                foreach (var entry in incoming.Entries.Take(3))
                    Wrapped($"• {string.Join(" / ", entry.English.Concat(entry.Japanese))} → {entry.Meaning} {entry.Context}");
                if (incoming.Entries.Length > 3) ImGui.TextDisabled("First 3 entries shown.");
            }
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

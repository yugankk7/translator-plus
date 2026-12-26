using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using RebornMaterial;
using Dalamud.Configuration;
using TLPlus.Core;

namespace TLPlus;

[Serializable]
public sealed class Settings : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public bool Enabled;
    public bool TranslationImprovementMode;
    public int Accent;
    public TranslationSettings Translation = new();
    public byte[]? ProtectedKey;
    public CreditEstimate? Credits;
    // Serialized separately so a bad language definition cannot prevent loading other preferences.
    public string? LanguageData;

    internal Settings WithCredits(CreditEstimate? credits)
    {
        var copy = (Settings)MemberwiseClone();
        copy.Credits = credits;
        return copy;
    }

    internal Settings WithLanguage(string? data)
    {
        var copy = (Settings)MemberwiseClone();
        copy.LanguageData = data;
        return copy;
    }

    public string? ReadKey()
    {
        if (ProtectedKey == null) return null;
        var bytes = ProtectedData.Unprotect(ProtectedKey, null, DataProtectionScope.CurrentUser);
        try { return Encoding.UTF8.GetString(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public static byte[] Protect(string key)
    {
        var bytes = Encoding.UTF8.GetBytes(key);
        try { return ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
}

internal sealed class OpenAiModelPicker
{
    private static readonly (string Id, string Label)[] Models =
    [
        ("gpt-4.1-mini", "GPT-4.1 mini"),
        ("gpt-4.1-nano", "GPT-4.1 nano"),
        ("gpt-4.1", "GPT-4.1"),
        ("gpt-4o-mini", "GPT-4o mini"),
        ("gpt-4o", "GPT-4o"),
        ("gpt-5.4-mini", "GPT-5.4 mini"),
        ("gpt-5.4-nano", "GPT-5.4 nano"),
        ("gpt-5.4", "GPT-5.4"),
        ("gpt-6-luna", "GPT-6 Luna"),
        ("gpt-6-sol", "GPT-6 Sol"),
        ("gpt-6-astra", "GPT-6 Astra"),
        ("gpt-6.1-terra", "GPT-6.1 Terra"),
        ("gpt-6.1-sol", "GPT-6.1 Sol"),
        ("gpt-6.2-sol", "GPT-6.2 Sol"),
        ("gpt-6.2-astra", "GPT-6.2 Astra"),
        ("gpt-6.3-astra", "GPT-6.3 Astra")
    ];
    private readonly (string Id, string Label)[] choices;
    public readonly string[] Labels;
    public int Index;
    public string ModelId => choices[Index].Id;

    public OpenAiModelPicker(string? model)
    {
        var savedModel = string.IsNullOrWhiteSpace(model) ? new TranslationSettings().Model : model.Trim();
        Index = Array.FindIndex(Models, m => m.Id == savedModel);
        choices = Models;
        if (Index < 0)
        {
            // Keep an older, manually entered ID until the user chooses a replacement.
            Index = Models.Length;
            choices = [.. Models, (savedModel, "Keep saved model (unlisted)")];
        }
        Labels = choices.Select(m => m.Label).ToArray();
    }
}

internal sealed class SettingsWindow : M3ShellWindow
{
    private readonly Action<Settings, bool> save;
    private readonly Func<CreditEstimate?> credits;
    private string balance = "";
    private bool clearBalance;
    internal bool CreditSaveFailed { get; set; }
    private readonly Func<RecordingWriter?> recorder;
    private readonly Func<string> recordingFolder;
    private readonly Action<LanguageBook> saveLibrary;
    private LanguageEditor? language;
    private bool improvement;
    private Task<bool>? opening;
    private int accent;
    private static readonly uint[] Colors = [0x4285D4, 0x935ACD, 0x009688, 0xDB6257];

    public SettingsWindow(Action<Settings, bool> save, Action<LanguageBook> saveLibrary, Func<RecordingWriter?> recorder,
        Func<string> recordingFolder, Func<CreditEstimate?> credits)
        : base("TL+ settings", "tlplus", "TL+", "TL+", new(820, 600),
            new WindowSizeConstraints { MinimumSize = new(520, 380), MaximumSize = new(4096, 4096) })
    {
        this.save = save;
        this.credits = credits;
        this.saveLibrary = saveLibrary;
        this.recorder = recorder;
        this.recordingFolder = recordingFolder;
        AddPage(new("general", "General", FontAwesomeIcon.Cog, "", "Translation and OpenAI access", General));
        AddPage(new("incoming", "Incoming", FontAwesomeIcon.ArrowDown, "", "Choose which messages to read", Incoming));
        AddPage(new("outgoing", "Outgoing", FontAwesomeIcon.ArrowUp, "", "Translate and send with /tl", Outgoing));
        AddPage(new("recording", "Recording", FontAwesomeIcon.Database, "", "Translation improvement", Recording));
        AddPage(new("appearance", "Appearance", FontAwesomeIcon.Palette, "", "Customize TL+", Appearance));
        AddPage(new("advanced", "Library", FontAwesomeIcon.Book, "", "Translation Library and Local Dictionary", Advanced));
    }

    private byte incomingCwls;
    private bool enabled, party, say, forget, additionalContext, includeTells;
    private int source, scope;
    private OpenAiModelPicker model = new(null);
    private string read = "", write = "", key = "", error = "";
    private byte[]? protectedKey;

    public void Open(Settings current, LanguageBook book, string? warning)
    {
        if (IsOpen) return;
        accent = Math.Clamp(current.Accent, 0, Colors.Length - 1);
        ApplyAccent();
        language ??= new LanguageEditor(current.LanguageData, book, warning, saveLibrary);
        var options = current.Translation;
        enabled = current.Enabled;
        improvement = current.TranslationImprovementMode;
        protectedKey = current.ProtectedKey;
        additionalContext = options.AdditionalContext;
        scope = (int)options.Scope;
        includeTells = options.IncludeTells;
        party = options.Party;
        say = options.Say;
        incomingCwls = options.IncomingCwls;
        model = new(options.Model);
        read = options.ReadLanguage;
        write = options.WriteLanguage;
        source = options.IncomingSource == "English" ? 1 : 0;
        forget = clearBalance = false;
        balance = key = error = "";
        IsOpen = true;
    }

    public override void OnClose()
    {
        key = "";
        if (language?.Saving != true) language = null;
        base.OnClose();
    }

    private void General()
    {
        using (M3Card.Begin("translation", "Translation", FontAwesomeIcon.Language))
        {
            M3Widgets.RowSwitch("Enable TL+", ref enabled,
                "Selected messages and recent Party text go to OpenAI. API fees may apply.");
            if (recorder() is { Stopped: false }) ImGui.TextWrapped("Recording enabled • Chat content is saved locally.");
            M3Widgets.RowCombo("OpenAI model", ref model.Index, model.Labels);
        }
        using (M3Card.Begin("access", "OpenAI access", FontAwesomeIcon.Key))
        {
            M3Widgets.RowText(protectedKey == null ? "API key" : "Replace saved key", ref key,
                supporting: "Protected with Windows DPAPI for this user.", maxLength: 512, password: true);
            if (protectedKey != null)
                M3Widgets.RowSwitch("Remove saved key and disable TL+", ref forget);
        }
        CreditPanel();
        Actions();
    }

    private void CreditPanel()
    {
        using var card = M3Card.Begin("credits", "OpenAI credits", FontAwesomeIcon.Wallet);
        var current = credits();
        if (current != null)
        {
            ImGui.TextWrapped(current.Summary);
            if (current.Incomplete)
                ImGui.TextWrapped("Some usage could not be priced. Check billing and update your balance.");
            if (CreditSaveFailed) ImGui.TextWrapped("Could not save the estimate. TL+ will retry.");
        }
        if (M3Widgets.Button("billing", "View live balance in browser"))
        {
            try { Dalamud.Utility.Util.OpenLink("https://platform.openai.com/settings/organization/billing/overview"); }
            catch (Exception) { error = "Open platform.openai.com and go to Settings → Billing."; }
        }
        ImGui.TextWrapped("Only OpenAI shows the live balance. Enter it below to estimate remaining credit from TL+ usage. Update after top-ups or spending elsewhere.");
        if (forget) { ImGui.TextWrapped("Removing the key also clears the estimate."); return; }
        if (!CreditMeter.HasPrices(model.ModelId))
            ImGui.TextWrapped("No price available for this model. Its usage will be excluded.");
        if (current != null && key.Length == 0)
            M3Widgets.RowSwitch("Clear estimate on save", ref clearBalance);
        else clearBalance = false;
        if (!clearBalance)
            M3Widgets.RowText("Current balance (USD)", ref balance, maxLength: 16,
                supporting: key.Length > 0 || current == null ? "Optional. Enter an amount like 5.00 and save. A new key resets the estimate." :
                "Leave blank to keep tracking, or enter a new balance and save.");
    }

    internal static bool TryBalance(string value, out decimal amount) =>
        decimal.TryParse(value.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount)
        && amount >= 0;

    private void Incoming()
    {
        using (M3Card.Begin("read", "Incoming translation", FontAwesomeIcon.Language))
        {
            M3Widgets.RowText("Read in", ref read, maxLength: 48,
                supporting: "Right-click a Party Finder description and choose Translate to send it to OpenAI.");
            M3Widgets.RowCombo("Read from", ref scope,
                ["Selected channels", "General tab (Japanese)", "All player channels (Japanese)"]);
            if (scope == (int)IncomingScope.Selected)
                M3Widgets.RowCombo("Incoming source", ref source, ["Japanese", "English"]);
            else
                M3Widgets.RowSwitch("Include private incoming tells", ref includeTells,
                    (scope == (int)IncomingScope.General
                        ? "New lines in the first tab, including NPC and game text."
                        : "All player channels, even those hidden from General.") +
                    " Only messages containing kana or kanji go to OpenAI.");
            M3Widgets.RowSwitch("Include recent Say and CWLS messages", ref additionalContext,
                "OpenAI receives up to 6 incoming lines from the same channel within the last 2 minutes.");
        }
        if (scope == (int)IncomingScope.Selected)
        {
            using (M3Card.Begin("channels", "Chat channels", FontAwesomeIcon.Comments))
            {
                M3Widgets.RowSwitch("Party", ref party);
                M3Widgets.RowSwitch("Say", ref say);
            }
            using var linkshells = M3Card.Begin("cwls", "Cross-world linkshells", FontAwesomeIcon.Users);
            for (var i = 0; i < 8; i++)
            {
                var selected = (incomingCwls & (1 << i)) != 0;
                if (M3Widgets.RowSwitch($"CWLS {i + 1}", ref selected))
                    incomingCwls ^= (byte)(1 << i);
            }
        }
        Actions();
    }

    private void Outgoing()
    {
        using (M3Card.Begin("write", "Outgoing translation", FontAwesomeIcon.PaperPlane))
        {
            M3Widgets.RowText("Write in", ref write, maxLength: 48,
                supporting: "/tl sends to the selected Party, Say (public) or CWLS 1–8 channel.");
            ImGui.TextWrapped("Check the destination with /tl --where. Changing channels cancels a pending message.");
        }
        Actions();
    }

    private void Recording()
    {
        using (M3Card.Begin("improvement", "Local recordings", FontAwesomeIcon.Database))
        {
            M3Widgets.RowSwitch("Translation Improvement Mode", ref improvement,
                "Save to apply. Records chat content, context, API results and outgoing messages locally.");
            ImGui.TextWrapped("Private tells are excluded. Names and personal details may remain. " +
                "Recordings are compressed, unencrypted and never uploaded automatically. " +
                "Up to 250 MiB or 30 days, cleaned up on writes.");
            var active = recorder();
            bool running = active is { Stopped: false };
            ImGui.TextWrapped(running ? "● Recording enabled" :
                active is { Completion.IsCompleted: false } ? "Recording stopped • Flushing" : "Recording off");
            if (improvement && !enabled) ImGui.TextWrapped("Recording requires TL+ to be enabled.");
            if (active != null)
            {
                ImGui.TextWrapped($"Saved {active.Saved:N0} records ({active.Written / 1024.0:N1} KiB)  •  " +
                    $"Buffered {active.Buffered / 1024.0:N1} KiB  •  Dropped {active.Dropped:N0}");
                if (active.LastFlush != 0)
                    ImGui.TextWrapped($"Last flush {DateTimeOffset.FromUnixTimeSeconds(active.LastFlush).LocalDateTime:G}");
                if (active.Dropped > 0)
                    ImGui.TextWrapped("Some records could not be saved. Check disk space and folder permissions.");
                if (running && M3Widgets.Button("flush", "Flush now")) active.Flush();
            }
            if (M3Widgets.Button("folder", "Open recording folder") && opening is not { IsCompleted: false })
            {
                try
                {
                    string path = recordingFolder();
                    opening = Task.Run(() =>
                    {
                        try
                        {
                            if (!Directory.Exists(path)) return false;
                            using var process = System.Diagnostics.Process.Start(
                                new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
                            return true;
                        }
                        catch (Exception) { return false; }
                    });
                }
                catch (Exception) { opening = Task.FromResult(false); }
            }
            if (opening is { IsCompletedSuccessfully: true, Result: false })
                ImGui.TextWrapped("Cannot open the folder. It is created on the first successful flush.");
        }
        Actions();
    }

    private void ApplyAccent() => M3.Settings.UiAccentColor = M3ColorMath.FromRgb(Colors[accent]);

    private void Appearance()
    {
        using (M3Card.Begin("theme", "Theme", FontAwesomeIcon.Palette))
        {
            if (M3Widgets.RowCombo("Accent color", ref accent, ["Blue", "Violet", "Teal", "Coral"]))
                ApplyAccent();
        }
        Actions();
    }

    private bool libraryRequested;
    internal void ShowLibrary() => libraryRequested = true;

    // RebornMaterial checks the native ImGui frame when switching pages.
    internal void ApplyNavigation()
    {
        if (!libraryRequested || !IsOpen) return;
        libraryRequested = false;
        ShowPage("advanced");
        language?.ShowLibrary();
    }

    internal void FinishLibrarySave()
    {
        if (language?.Saving != true) return;
        language.FinishPending();
        if (!IsOpen && !language.Saving) language = null;
    }

    internal void SyncLibrary(LanguageBook next) => language?.Sync(next);

    private void Advanced()
    {
        language?.Draw();
    }

    private void Actions()
    {
        if (error.Length != 0) ImGui.TextWrapped(error);
        if (M3Widgets.Button("save", forget ? "Remove key and save" : "Save",
            forget ? M3ButtonStyle.Danger : M3ButtonStyle.Filled)) Save();
        ImGui.SameLine();
        if (M3Widgets.Button("cancel", "Cancel")) IsOpen = false;
    }

    private void Save()
    {
        if (language?.Editing == true)
        {
            error = "Finish or cancel the edit in Library before saving.";
            return;
        }
        if (!forget && !Enum.IsDefined((IncomingScope)scope))
        {
            error = "Choose which channels to read.";
            return;
        }
        if (!forget && (!ChatText.IsSafeLocal(model.ModelId) || !ChatText.IsSafeLocal(read) ||
            !ChatText.IsSafeLocal(write) || (key.Length != 0 && !OpenAiTranslator.ValidKey(key.Trim()))))
        {
            error = "Check the model, languages and API key.";
            return;
        }

        try
        {
            var secret = forget ? null : key.Length == 0 ? protectedKey : Settings.Protect(key.Trim());
            if (enabled && !forget && secret == null)
            {
                error = "Enter an OpenAI key to enable TL+.";
                return;
            }
            CreditEstimate? reset = null;
            if (!forget && !clearBalance && !string.IsNullOrWhiteSpace(balance))
            {
                if (!TryBalance(balance, out var amount))
                {
                    error = "Enter a non-negative USD balance like 5.00 in General.";
                    return;
                }
                reset = new(amount);
            }
            save(new Settings
            {
                LanguageData = language?.Save(),
                Accent = accent,
                TranslationImprovementMode = improvement,
                Enabled = enabled && !forget,
                ProtectedKey = secret,
                Credits = reset,
                Translation = new(read.Trim(), write.Trim(), model.ModelId,
                    source == 0 ? "Japanese" : "English", party, say, incomingCwls,
                    additionalContext, (IncomingScope)scope, includeTells)
            }, reset != null || clearBalance || forget);
            IsOpen = false;
        }
        catch (InvalidDataException)
        {
            error = "Cannot save language settings. Check the size of your entries.";
        }
        catch (Exception)
        {
            error = "Unable to protect the key or save settings. Check Windows and plugin storage.";
        }
    }
}

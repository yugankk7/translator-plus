using System.Security.Cryptography;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Configuration;
using TLPlus.Core;

namespace TLPlus;

[Serializable]
public sealed class Settings : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public bool Enabled;
    public TranslationSettings Translation = new();
    public byte[]? ProtectedKey;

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

internal sealed class SettingsWindow(Action<Settings> save)
{
    private byte incomingCwls;
    private bool open, enabled, party, say, forget, additionalContext, includeTells;
    private int source, scope;
    private OpenAiModelPicker model = new(null);
    private string read = "", write = "", key = "", error = "";
    private byte[]? protectedKey;

    public void Open(Settings current)
    {
        if (open) return;
        var options = current.Translation;
        enabled = current.Enabled;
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
        forget = false;
        key = error = "";
        open = true;
    }

    public void Draw()
    {
        if (!open) return;
        if (ImGui.Begin("TL+ settings", ref open, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.Checkbox("Enable TL+", ref enabled);
            ImGui.TextUnformatted("Selected messages and recent Party text go to OpenAI. API fees may apply.");
            ImGui.TextUnformatted("The key is protected with Windows DPAPI for this user.");
            ImGui.InputText(protectedKey == null ? "API key" : "Replace saved key", ref key, 512,
                ImGuiInputTextFlags.Password);
            if (protectedKey != null) ImGui.Checkbox("Remove saved key and disable TL+", ref forget);
            ImGui.Combo("OpenAI model", ref model.Index, model.Labels, model.Labels.Length);
            ImGui.Separator();
            ImGui.TextUnformatted("Incoming only • Choose which channels to read.");
            ImGui.Combo("Read from", ref scope,
                ["Selected channels", "General tab (Japanese)", "All player channels (Japanese)"], 3);
            if (scope == (int)IncomingScope.Selected)
            {
                ImGui.Combo("Incoming source", ref source, ["Japanese", "English"], 2);
                ImGui.Checkbox("Party", ref party);
                ImGui.SameLine();
                ImGui.Checkbox("Say", ref say);
                ImGui.TextUnformatted("Cross-world linkshells");
                for (var i = 0; i < 8; i++)
                {
                    if (i % 4 != 0) ImGui.SameLine();
                    var selected = (incomingCwls & (1 << i)) != 0;
                    if (ImGui.Checkbox($"CWLS {i + 1}", ref selected))
                        incomingCwls ^= (byte)(1 << i);
                }
            }
            else
            {
                ImGui.TextUnformatted(scope == (int)IncomingScope.General
                    ? "New lines in the first tab, including NPC and game text."
                    : "All player channels, even those hidden from General.");
                ImGui.TextUnformatted("Only messages containing kana or kanji go to OpenAI.");
                ImGui.Checkbox("Include private incoming tells", ref includeTells);
            }
            ImGui.Checkbox("Include recent text from the same Say or CWLS channel", ref additionalContext);
            ImGui.TextUnformatted("Context sent to OpenAI: up to 6 incoming lines per channel, 2 minutes.");
            ImGui.InputText("Read in", ref read, 48);
            ImGui.Separator();
            ImGui.TextUnformatted("Outgoing • /tl uses the channel selected in FFXIV.");
            ImGui.InputText("Write in", ref write, 48);
            ImGui.TextUnformatted("Party, Say (public) or CWLS 1–8. Check with /tl --where.");
            ImGui.TextUnformatted("Changing channels cancels a pending message.");
            if (error.Length != 0) ImGui.TextUnformatted(error);
            if (ImGui.Button("Save")) Save();
            ImGui.SameLine();
            if (ImGui.Button("Cancel")) open = false;
        }
        ImGui.End();
        if (!open) key = "";
    }

    private void Save()
    {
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
            save(new Settings
            {
                Enabled = enabled && !forget,
                ProtectedKey = secret,
                Translation = new(read.Trim(), write.Trim(), model.ModelId,
                    source == 0 ? "Japanese" : "English", party, say, incomingCwls,
                    additionalContext, (IncomingScope)scope, includeTells)
            });
            open = false;
        }
        catch (Exception)
        {
            error = "Unable to protect the key or save settings. Check Windows and plugin storage.";
        }
    }
}

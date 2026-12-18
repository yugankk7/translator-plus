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

internal sealed class SettingsWindow(Action<Settings> save)
{
    private static readonly string[] Destinations = Enum.GetValues<ChatChannel>().Where(c => c.CanSend())
        .Select(channel => channel == ChatChannel.Say ? "Say (public)" : channel.Label()).ToArray();

    internal static string Route(ChatChannel channel) => channel switch
    {
        ChatChannel.Party => "/tl → Party (requires a verified party).",
        ChatChannel.Say => "/tl → Say (public to nearby players).",
        _ when channel.CwlsSlot() is int slot => $"/tl → CWLS {slot} (check this character's slot).",
        _ => "Choose a valid /tl destination."
    };

    private byte incomingCwls;
    private bool open, enabled, party, say, forget, additionalContext, includeTells;
    private int source, destination, scope;
    private string model = "", read = "", write = "", key = "", error = "";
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
        model = options.Model;
        read = options.ReadLanguage;
        write = options.WriteLanguage;
        source = options.IncomingSource == "English" ? 1 : 0;
        destination = options.Destination.CanSend() ? (int)options.Destination : -1;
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
            ImGui.InputText("OpenAI model", ref model, 96);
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
            ImGui.TextUnformatted("Outgoing only • /tl ignores active chat. Check with /tl --where.");
            ImGui.InputText("Write in", ref write, 48);
            ImGui.Combo("/tl destination", ref destination, Destinations, Destinations.Length);
            ImGui.TextUnformatted(Route((ChatChannel)destination));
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
        if (!forget && (!((ChatChannel)destination).CanSend() || !Enum.IsDefined((IncomingScope)scope)))
        {
            error = "Select a valid /tl destination.";
            return;
        }
        if (!forget && (!ChatText.IsSafeLocal(model) || !ChatText.IsSafeLocal(read) ||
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
                Translation = new(read.Trim(), write.Trim(), model.Trim(),
                    source == 0 ? "Japanese" : "English", party, say, (ChatChannel)destination, incomingCwls,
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

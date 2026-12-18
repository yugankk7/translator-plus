using Dalamud.Game.Chat;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using TLPlus.Core;

namespace TLPlus;

public sealed class Plugin : IDalamudPlugin, IChatPort
{
    private const string Command = "/tl";
    private readonly IDalamudPluginInterface plugin;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IChatGui chat;
    private readonly IPlayerState player;
    private readonly IPartyList party;
    private readonly IClientState client;
    private readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(15),
        MaxResponseContentBufferSize = 256 * 1024
    };
    private readonly SettingsWindow window;
    private readonly bool registered;
    private readonly Action<string> send;
    private readonly ITranslator? translatorOverride;
    private Settings settings;
    private GameSession? session;
    private TranslationEngine? engine;

    public Plugin(IDalamudPluginInterface plugin, ICommandManager commands, IFramework framework,
        IChatGui chat, IPlayerState player, IPartyList party, IClientState client)
        : this(plugin, commands, framework, chat, player, party, client, ECommons.Automation.Chat.SendMessage, null)
    {
    }

    internal Plugin(IDalamudPluginInterface plugin, ICommandManager commands, IFramework framework,
        IChatGui chat, IPlayerState player, IPartyList party, IClientState client,
        Action<string> send, ITranslator? translatorOverride)
    {
        this.send = send;
        this.translatorOverride = translatorOverride;
        this.plugin = plugin;
        this.commands = commands;
        this.framework = framework;
        this.chat = chat;
        this.player = player;
        this.party = party;
        this.client = client;
        settings = plugin.GetPluginConfig() as Settings ?? new Settings();
        window = new SettingsWindow(Save);
        registered = commands.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Translate and send to the configured destination (default Party). /tl --where checks the destination. /tl opens settings."
        });
        if (!registered) Error("/tl is already registered. Outgoing translation is unavailable.");
        plugin.UiBuilder.OpenMainUi += OpenSettings;
        plugin.UiBuilder.OpenConfigUi += OpenSettings;
        plugin.UiBuilder.Draw += window.Draw;
        framework.Update += Update;
        chat.ChatMessage += OnChat;
    }

    private void OpenSettings() => window.Open(settings);

    private void Save(Settings value)
    {
        plugin.SavePluginConfig(value);
        Reset();
        settings = value;
    }

    private void Reset()
    {
        var pending = engine?.HasOutgoing == true;
        engine?.Dispose();
        engine = null;
        session = null;
        if (pending) Error("Session or settings changed. Pending /tl cancelled.");
    }

    private void Update(IFramework _)
    {
        if (session?.Current() == false) Reset();
        engine?.Tick();
    }

    private bool PlayerReady => framework.IsInFrameworkUpdateThread && client.IsLoggedIn &&
        player.IsLoaded && player.ContentId != 0;

    private bool Ready(ChatChannel channel)
    {
        if (session?.Current() == false) Reset();
        session ??= new GameSession(client, player, party);
        if (channel == ChatChannel.Party && !session.HasParty) return false;
        if (engine == null)
        {
            var translator = translatorOverride ?? new OpenAiTranslator(http, settings.ReadKey, settings.Translation.Model);
            engine = new TranslationEngine(translator, this, settings.Translation, TimeProvider.System);
        }
        return true;
    }

    private void OnCommand(string command, string arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
        {
            OpenSettings();
            return;
        }
        arguments = arguments.TrimStart();
        if (arguments.StartsWith("--", StringComparison.Ordinal))
        {
            if (!arguments.TrimEnd().Equals("--where", StringComparison.OrdinalIgnoreCase))
                Error("Unknown option. Use /tl --where or /tl for settings. Nothing was sent.");
            else if (!Enum.IsDefined(settings.Translation.Destination))
                Error("Invalid destination. Open /tl and select a channel.");
            else
                chat.Print($"[TL+] {SettingsWindow.Route(settings.Translation.Destination)} " +
                    "Active chat is ignored. Open /tl to change.");
            return;
        }
        if (!Enum.IsDefined(settings.Translation.Destination))
            Error("Invalid destination. Open /tl and select a channel. Nothing was sent.");
        else if (!settings.Enabled || settings.ProtectedKey == null)
            Error("Configure an OpenAI key and enable TL+ with /tl first.");
        else if (!PlayerReady)
            Error("Player session unavailable. Try /tl again when your character is ready.");
        else if (!Ready(settings.Translation.Destination))
            Error("Cannot verify Party. Join a party or use /tl to select a CWLS slot or Say.");
        else
            engine!.Outgoing(arguments);
    }

    private void OnChat(IHandleableChatMessage line)
    {
        if (!settings.Enabled || settings.ProtectedKey == null ||
            ChatAdapter.Channel(line.LogKind) is not { } channel || !settings.Translation.ListensTo(channel) ||
            !PlayerReady || !Ready(channel)) return;
        var speaker = ChatAdapter.OtherPlayer(line, player.CharacterName);
        if (speaker != null)
            engine!.Incoming(channel, speaker, line.Message.TextValue);
    }

    void IChatPort.ShowLocal(ChatChannel channel, string speaker, string translation) =>
        chat.Print($"[TL+][{channel.Label()}] {speaker}: {translation}");

    void IChatPort.SendExplicit(ChatChannel destination, string translation)
    {
        if (!registered || !settings.Enabled || destination != settings.Translation.Destination ||
            !framework.IsInFrameworkUpdateThread || session?.Current() != true ||
            (destination == ChatChannel.Party && !session.HasParty))
        {
            Error("Destination changed. Nothing was sent.");
            return;
        }
        send(ChatAdapter.Command(destination, translation));
    }

    void IChatPort.ShowError(string message) => Error(message);
    private void Error(string message) => chat.PrintError($"[TL+] {message}");

    public void Dispose()
    {
        chat.ChatMessage -= OnChat;
        framework.Update -= Update;
        plugin.UiBuilder.Draw -= window.Draw;
        plugin.UiBuilder.OpenMainUi -= OpenSettings;
        plugin.UiBuilder.OpenConfigUi -= OpenSettings;
        if (registered) commands.RemoveHandler(Command);
        engine?.Dispose();
        http.Dispose();
    }
}

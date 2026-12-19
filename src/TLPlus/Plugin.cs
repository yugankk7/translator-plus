using RebornMaterial;
using Dalamud.Interface.Windowing;
using Dalamud.Game.Chat;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Game.Text;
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
    private readonly IContextMenu? contextMenu;
    private bool disposed;
    private readonly IPlayerState player;
    private readonly Func<PartyRoster> readParty;
    private readonly IClientState client;
    private readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TranslationEngine.RequestTimeout,
        MaxResponseContentBufferSize = 256 * 1024
    };
    private readonly SettingsWindow window;
    private readonly bool registered;
    private readonly WindowSystem windows = new("TLPlus");
    private readonly Action<string> send;
    private readonly ITranslator? translatorOverride;
    private readonly GeneralTab general;
    private readonly Func<ChatSelection?> readSelection;
    private ChatSelection? pendingSelection;
    private Settings settings;
    private GameSession? session;
    private TranslationEngine? engine;

    public Plugin(IDalamudPluginInterface plugin, ICommandManager commands, IFramework framework,
        IChatGui chat, IPlayerState player, IPartyList party, IClientState client, IGameGui gameGui,
        ICondition conditions, IContextMenu contextMenu)
        : this(plugin, commands, framework, chat, player, party, client, ECommons.Automation.Chat.SendMessage, null,
            () => GeneralTab.Read(gameGui), ChatSelection.Read, () => PartyRoster.Read(party, conditions), contextMenu)
    {
    }

    internal Plugin(IDalamudPluginInterface plugin, ICommandManager commands, IFramework framework,
        IChatGui chat, IPlayerState player, IPartyList party, IClientState client,
        Action<string> send, ITranslator? translatorOverride, Func<string?>? readGeneral = null,
        Func<ChatSelection?>? readSelection = null, Func<PartyRoster>? readParty = null,
        IContextMenu? contextMenu = null)
    {
        this.readSelection = readSelection ?? (() => null);
        general = new GeneralTab(readGeneral ?? (() => null));
        this.send = send;
        this.translatorOverride = translatorOverride;
        this.plugin = plugin;
        this.commands = commands;
        this.framework = framework;
        this.chat = chat;
        this.player = player;
        this.readParty = readParty ?? (() => PartyRoster.Regular(party));
        this.client = client;
        settings = plugin.GetPluginConfig() as Settings ?? new Settings();
        window = new SettingsWindow(Save);
        windows.AddWindow(window);
        registered = commands.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Translate and send to the selected Party, Say (public) or CWLS channel. /tl --where checks the selection. /tl opens settings."
        });
        if (!registered) Error("/tl is already registered. Outgoing translation is unavailable.");
        plugin.UiBuilder.OpenMainUi += OpenSettings;
        plugin.UiBuilder.OpenConfigUi += OpenSettings;
        plugin.UiBuilder.Draw += DrawSettings;
        framework.Update += Update;
        chat.CheckMessageHandled += BeforeChat;
        chat.ChatMessageUnhandled += OnChat;
        this.contextMenu = contextMenu;
        if (contextMenu != null) contextMenu.OnMenuOpened += OnMenuOpened;
    }

    private void DrawSettings()
    {
        if (!M3.IsInitialized)
        {
            if (!window.IsOpen) return;
            M3.Initialize(plugin);
            M3Brand.Name = "TL+";
            M3Brand.Version = typeof(Plugin).Assembly.GetName().Version?.ToString(3) ?? "";
            M3Brand.SetLogoResource(typeof(Plugin).Assembly, "TLPlus.icon.png");
            M3Brand.FallbackIcon = Dalamud.Interface.FontAwesomeIcon.Language;
        }
        M3.BeginFrame();
        windows.Draw();
    }

    private void OpenSettings() => window.Open(settings);

    internal void Save(Settings value)
    {
        plugin.SavePluginConfig(value);
        Reset();
        settings = value;
    }

    private void Reset()
    {
        var pending = engine?.HasOutgoing == true;
        engine?.Dispose();
        general.Clear();
        engine = null;
        pendingSelection = null;
        session = null;
        if (pending) Error("Session or settings changed. Pending /tl cancelled.");
    }

    private void Update(IFramework _)
    {
        if (disposed || !framework.IsInFrameworkUpdateThread) return;
        if (session?.Current() == false) Reset();
        if (engine is not { } current) return;
        if (current.HasOutgoing && (pendingSelection == null || CurrentSelection() != pendingSelection))
        {
            current.CancelOutgoing();
            pendingSelection = null;
            Error("Chat channel changed or unavailable. Pending /tl cancelled. Nothing was sent.");
        }
        general.Tick(current);
        current.Tick();
        if (current == engine && !current.HasOutgoing) pendingSelection = null;
    }

    private bool PlayerReady => framework.IsInFrameworkUpdateThread && client.IsLoggedIn &&
        player.IsLoaded && player.ContentId != 0;

    private string? Prepare(ChatChannel channel)
    {
        if (session?.Current() == false) Reset();
        session ??= new GameSession(client, player, readParty);
        if (channel == ChatChannel.Party && session.PartyError is { } error) return error;
        if (engine == null)
        {
            var translator = translatorOverride ?? new OpenAiTranslator(http, settings.ReadKey, settings.Translation.Model);
            engine = new TranslationEngine(translator, this, settings.Translation, TimeProvider.System);
        }
        return null;
    }

    private void OnMenuOpened(IMenuOpenedArgs args)
    {
        if (disposed || !PlayerReady || args.AddonName != "LookingForGroupDetail") return;
        var listing = PartyFinderListing.Read(args.AddonPtr);
        if (listing == null) return;
        args.AddMenuItem(new MenuItem
        {
            UseDefaultPrefix = true,
            Name = "Translate",
            OnClicked = _ => TranslateListing(listing)
        });
    }

    private void TranslateListing(PartyFinderListing listing)
    {
        if (disposed || !PlayerReady) return;
        if (!settings.Enabled || settings.ProtectedKey == null)
        {
            Error("Configure an OpenAI key and enable TL+ with /tl first.");
            return;
        }
        Prepare(ChatChannel.PartyFinder);
        engine!.TranslateListing(listing.Recruiter, listing.Description);
    }

    private void OnCommand(string command, string arguments)
    {
        if (disposed || !framework.IsInFrameworkUpdateThread) return;
        if (string.IsNullOrWhiteSpace(arguments))
        {
            OpenSettings();
            return;
        }
        arguments = arguments.TrimStart();
        bool preview = arguments.TrimEnd().Equals("--where", StringComparison.OrdinalIgnoreCase);
        if (!preview && arguments.StartsWith("--", StringComparison.Ordinal))
            Error("Unknown option. Use /tl --where or /tl for settings. Nothing was sent.");
        else if (!preview && (!settings.Enabled || settings.ProtectedKey == null))
            Error("Configure an OpenAI key and enable TL+ with /tl first.");
        else if (CurrentSelection() is not { } selection)
            Error("Cannot read the FFXIV chat channel. Nothing was sent.");
        else if (selection.Resolve(out var reason) is not { } channel)
            Error($"{reason} Nothing was sent.");
        else if (preview)
        {
            if (channel == ChatChannel.Party && readParty().Error(player.ContentId) is { } problem)
                Error(problem);
            else
                chat.Print($"[TL+] /tl → {channel.Label()}" +
                    (channel == ChatChannel.Say ? " (public to nearby players)" : ""));
        }
        else if (Prepare(channel) is { } error)
            Error(error);
        else if (engine!.Outgoing(channel, arguments))
            pendingSelection = selection;
    }

    private ChatSelection? CurrentSelection()
    {
        if (!PlayerReady) return null;
        try { return readSelection(); }
        catch (Exception) { return null; }
    }

    private void BeforeChat(IHandleableChatMessage line)
    {
        if (settings.Translation.Scope == IncomingScope.General) Receive(line, before: true);
    }

    private void OnChat(IChatMessage line) => Receive(line, before: false);

    private void Receive(IChatMessage line, bool before)
    {
        var options = settings.Translation;
        if (disposed || !settings.Enabled || settings.ProtectedKey == null || !PlayerReady || line.IsHandled ||
            ChatAdapter.Channel(line.LogKind) is not { } channel || !options.ListensTo(channel)) return;

        string text = line.Message.TextValue;
        if (text.Length > 1000 || !options.MatchesSource(text) || !ChatText.IsSafeLocal(text) ||
            text.Contains("[TL+]", StringComparison.Ordinal) || text.StartsWith("[CT]", StringComparison.Ordinal))
            return;

        var speaker = channel is ChatChannel.Game or ChatChannel.Npc ? line.Sender.TextValue
            : ChatAdapter.OtherPlayer(line, player.CharacterName);
        if (speaker == null || speaker.Contains("[TL+]", StringComparison.Ordinal) ||
            speaker.Contains("[CT]", StringComparison.Ordinal) || Prepare(channel) != null) return;
        if (string.IsNullOrWhiteSpace(speaker)) speaker = channel.Label();
        if (before) general.Before(line.LogKind, channel, speaker, text);
        else if (options.Scope == IncomingScope.General) general.After(line.LogKind, speaker, text);
        else engine!.Incoming(channel, speaker, text, (ushort)line.LogKind);
    }

    void IChatPort.ShowLocal(LocalTranslation line)
    {
        // Several buffered lines can drain in one update. Verify each one at the point of use.
        if (disposed || !framework.IsInFrameworkUpdateThread) return;
        if (session?.Current() != true)
        {
            Reset();
            return;
        }
        string label = line.Channel.Label();
        string sender = line.Speaker == label ? "" : line.Speaker + ": ";
        if (line.LogKind is not ushort kind)
        {
            string original = line.Channel == ChatChannel.PartyFinder ? line.Original + " || " : "";
            chat.Print($"[TL+][{label}] {sender}{original}{line.Translation}");
            return;
        }

        // Print locally with the original log kind so FFXIV applies its channel color and tab filters.
        // System messages may have no sender field in their native format.
        bool system = line.Channel == ChatChannel.Game;
        chat.Print(new XivChatEntry
        {
            Type = (XivChatType)kind,
            Name = system ? "" : $"[TL+] {line.Speaker}",
            Message = system ? $"[TL+][Game] {sender}{line.Translation}" : line.Translation,
            Silent = true
        });
    }

    void IChatPort.SendExplicit(ChatChannel destination, string translation)
    {
        if (!registered || !settings.Enabled || !destination.CanSend() ||
            !framework.IsInFrameworkUpdateThread || session?.Current() != true ||
            (destination == ChatChannel.Party && session.PartyError != null) ||
            pendingSelection is not { } original || original.Resolve(out _) != destination ||
            CurrentSelection() != original)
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
        if (disposed) return;
        disposed = true;
        if (contextMenu != null) contextMenu.OnMenuOpened -= OnMenuOpened;
        chat.CheckMessageHandled -= BeforeChat;
        chat.ChatMessageUnhandled -= OnChat;
        general.Clear();
        framework.Update -= Update;
        plugin.UiBuilder.Draw -= DrawSettings;
        plugin.UiBuilder.OpenMainUi -= OpenSettings;
        plugin.UiBuilder.OpenConfigUi -= OpenSettings;
        if (registered) commands.RemoveHandler(Command);
        engine?.Dispose();
        windows.RemoveAllWindows();
        if (M3.IsInitialized) M3.Dispose();
        http.Dispose();
    }
}

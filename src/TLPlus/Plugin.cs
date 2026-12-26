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

public sealed class Plugin : IDalamudPlugin, IChatPort, IVerifiedChatPort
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
    internal CreditMeter? Credits { get; private set; }
    private long nextCreditSave;
    private LanguageBook book;
    private string? languageWarning;
    private readonly Func<Encounter>? readDuty;
    private GameSession? session;
    private TranslationEngine? engine;
    internal RecordingWriter? Recorder { get; private set; }
    private bool recordingLoggedIn;
    private string RecordingFolder => Path.Combine(plugin.ConfigDirectory.FullName, "TranslationRecordings");

    public Plugin(IDalamudPluginInterface plugin, ICommandManager commands, IFramework framework,
        IChatGui chat, IPlayerState player, IPartyList party, IClientState client, IGameGui gameGui,
        ICondition conditions, IContextMenu contextMenu, IDutyState duty)
        : this(plugin, commands, framework, chat, player, party, client, ECommons.Automation.Chat.SendMessage, null,
            () => GeneralTab.Read(gameGui), ChatSelection.Read, () => PartyRoster.Read(party, conditions), contextMenu,
            () => CurrentDuty(client, duty))
    {
    }

    // Only a valid duty row matching the current territory contributes to Party chat.
    // Never use the player's location for a clicked listing.
    private static Encounter CurrentDuty(IClientState client, IDutyState duty)
    {
        var territory = duty.ContentFinderCondition.ValueNullable?.TerritoryType.RowId;
        if (territory != client.TerritoryType) return Encounter.Any;
        return territory switch
        {
            887 => Encounter.TEA, 1238 => Encounter.FRU, 968 => Encounter.DSR,
            1122 => Encounter.TOP, 733 => Encounter.UCoB, 777 => Encounter.UWU,
            _ => Encounter.Any
        };
    }

    internal Plugin(IDalamudPluginInterface plugin, ICommandManager commands, IFramework framework,
        IChatGui chat, IPlayerState player, IPartyList party, IClientState client,
        Action<string> send, ITranslator? translatorOverride, Func<string?>? readGeneral = null,
        Func<ChatSelection?>? readSelection = null, Func<PartyRoster>? readParty = null,
        IContextMenu? contextMenu = null, Func<Encounter>? readDuty = null)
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
        this.readDuty = readDuty;
        book = LanguageStorage.Load(settings.LanguageData, out languageWarning);
        Credits = settings.Credits == null ? null : new(settings.Credits);
        window = new SettingsWindow(Save, SaveLibrary, () => Recorder, () => RecordingFolder, () => Credits?.Current);
        ConfigureRecording();
        windows.AddWindow(window);
        registered = commands.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Translate and send to the selected Party, Say (public) or CWLS channel. /tl --where checks the selection. /tl --credits shows the local credit estimate. /tl opens settings. /tl glossary, list, search, enable or disable manage booklets locally. /tl -- <text> translates reserved words."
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
        window.ApplyNavigation();
        windows.Draw();
    }

    private void OpenSettings() => window.Open(settings, book, languageWarning);

    private void SaveLibrary(LanguageBook next)
    {
        var data = LanguageStorage.Save(next);
        if (data == settings.LanguageData) return;
        var updated = settings.WithLanguage(data);
        updated.Credits = Credits?.Current;
        plugin.SavePluginConfig(updated);
        window.CreditSaveFailed = false;
        settings = updated;
        book = next;
        languageWarning = null;
        // The session owns its glossary, request queue and cache as one snapshot.
        Reset();
    }

    private void Manage(LibraryCommand command)
    {
        void Print(string line) => chat.Print("[TL+] " + line);
        switch (command.Verb)
        {
            case "glossary":
                OpenSettings();
                window.ShowLibrary();
                return;
            case "list":
                foreach (var b in book.Booklets.Values.OrderBy(b => b.Category).ThenBy(b => b.Name))
                    Print($"{b.Name} ({b.Shorthand}) · {(b.Enabled ? "enabled" : "disabled")} · {book.Count(b.Id)} entries");
                return;
            case "search":
                var results = book.Search(command.Argument).Take(11).ToArray();
                foreach (var r in results.Take(10))
                {
                    var b = book.Booklets[r.BookId];
                    Print($"{b.Name} ({(b.Enabled ? "enabled" : "disabled")}) · {r.Keys} → {r.Meaning}" +
                        (r.Enabled ? "" : " (entry disabled)"));
                }
                if (results.Length == 0) Print("No matching terms.");
                if (results.Length > 10) Print("Showing 10 matches. Use /tl glossary to browse all results.");
                return;
            default:
                if (languageWarning != null) throw new InvalidDataException(languageWarning);
                var next = command.Toggle(book, out string feedback);
                SaveLibrary(next);
                window.SyncLibrary(book);
                Print(feedback);
                return;
        }
    }

    internal void Save(Settings value, bool resetCredits = false)
    {
        resetCredits |= !ReferenceEquals(settings.ProtectedKey, value.ProtectedKey);
        if (!resetCredits) value.Credits = Credits?.Current;
        bool languageChanged = settings.LanguageData != value.LanguageData;
        var warning = languageWarning;
        var next = languageChanged ? LanguageStorage.Load(value.LanguageData, out warning) : book;
        plugin.SavePluginConfig(value);
        if (resetCredits) Credits = value.Credits == null ? null : new(value.Credits);
        window.CreditSaveFailed = false;
        bool recordingOnly = !resetCredits && !languageChanged && settings.TranslationImprovementMode != value.TranslationImprovementMode &&
            settings.Enabled == value.Enabled && settings.Translation == value.Translation &&
            settings.Accent == value.Accent && ReferenceEquals(settings.ProtectedKey, value.ProtectedKey);
        if (!recordingOnly) Reset();
        settings = value;
        book = next;
        languageWarning = warning;
        ConfigureRecording();
    }

    // Keep disk writes off the response path and avoid saving the full library for every message.
    private void SaveCredits()
    {
        if (Credits?.Current is not { } current || current == settings.Credits) return;
        try
        {
            var updated = settings.WithCredits(current);
            plugin.SavePluginConfig(updated);
            settings = updated;
            window.CreditSaveFailed = false;
        }
        catch (Exception) { window.CreditSaveFailed = true; }
    }

    private void ConfigureRecording()
    {
        if (settings.TranslationImprovementMode && settings.Enabled)
        {
            if (Recorder is { Stopped: false }) return;
            try
            {
                Recorder = new RecordingWriter(new RecordingStore(RecordingFolder),
                    typeof(Plugin).Assembly.GetName().Version!.ToString(3), new(), TimeProvider.System);
                engine?.SetRecorder(Recorder);
                recordingLoggedIn = client.IsLoggedIn;
            }
            catch (Exception)
            {
                Recorder?.Dispose();
                Recorder = null;
            }
        }
        else
        {
            engine?.SetRecorder(null);
            Recorder?.Dispose();
        }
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
        window.FinishLibrarySave();
        if (Credits != null && Environment.TickCount64 >= nextCreditSave)
        {
            nextCreditSave = Environment.TickCount64 + 60_000;
            SaveCredits();
        }
        if (session?.Current() == false) Reset();
        if (Recorder is { Stopped: false })
        {
            bool loggedIn = client.IsLoggedIn;
            if (recordingLoggedIn && !loggedIn) Recorder.Flush();
            recordingLoggedIn = loggedIn;
        }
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
            var translator = translatorOverride ?? new OpenAiTranslator(http, settings.ReadKey, settings.Translation.Model)
                { Credits = Credits };
            engine = new TranslationEngine(translator, this, settings.Translation, TimeProvider.System) { Book = book };
            if (Recorder is { Stopped: false }) engine.SetRecorder(Recorder);
        }
        if (channel == ChatChannel.Party) engine.Duty = readDuty?.Invoke() ?? Encounter.Any;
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
        string original = arguments;
        arguments = arguments.TrimStart();
        bool escaped = arguments.Length > 2 && arguments.StartsWith("--", StringComparison.Ordinal) &&
            char.IsWhiteSpace(arguments[2]);
        if (escaped) arguments = arguments[2..].TrimStart();
        else
        {
            try
            {
                if (LibraryCommand.Parse(arguments) is { } management)
                {
                    Manage(management);
                    return;
                }
            }
            catch (InvalidDataException e) { Error(e.Message); return; }
            catch (Exception) { Error("Could not complete the local library command. Nothing was sent."); return; }
        }
        if (!escaped && arguments.TrimEnd().Equals("--credits", StringComparison.OrdinalIgnoreCase))
        {
            chat.Print("[TL+] " + (Credits?.Current.Summary ??
                "Set your OpenAI balance in /tl → General → OpenAI credits to see an estimate."));
            return;
        }
        bool preview = !escaped && arguments.TrimEnd().Equals("--where", StringComparison.OrdinalIgnoreCase);
        if (!escaped && !preview && arguments.StartsWith("--", StringComparison.Ordinal))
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
        else if (engine!.Outgoing(channel, arguments, original))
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
        if (before) general.Before(line.LogKind, channel, speaker, text, engine!.RecordingSession);
        else if (options.Scope == IncomingScope.General) general.After(line.LogKind, speaker, text);
        else engine!.Incoming(channel, speaker, text, (ushort)line.LogKind);
    }

    void IChatPort.ShowLocal(LocalTranslation line) => TryShowLocal(line);
    bool IVerifiedChatPort.TryShowLocal(LocalTranslation line) => TryShowLocal(line);

    private bool TryShowLocal(LocalTranslation line)
    {
        // Several buffered lines can drain in one update. Verify each one at the point of use.
        if (disposed || !framework.IsInFrameworkUpdateThread) return false;
        if (session?.Current() != true)
        {
            Reset();
            return false;
        }
        string label = line.Channel.Label();
        string sender = line.Speaker == label ? "" : line.Speaker + ": ";
        if (line.LogKind is not ushort kind)
        {
            string original = line.Channel == ChatChannel.PartyFinder ? line.Original + " || " : "";
            chat.Print($"[TL+][{label}] {sender}{original}{line.Translation}");
            return true;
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
        return true;
    }

    void IChatPort.SendExplicit(ChatChannel destination, string translation) => TrySendExplicit(destination, translation);
    bool IVerifiedChatPort.TrySendExplicit(ChatChannel destination, string translation) =>
        TrySendExplicit(destination, translation);

    private bool TrySendExplicit(ChatChannel destination, string translation)
    {
        if (!registered || !settings.Enabled || !destination.CanSend() ||
            !framework.IsInFrameworkUpdateThread || session?.Current() != true ||
            (destination == ChatChannel.Party && session.PartyError != null) ||
            pendingSelection is not { } original || original.Resolve(out _) != destination ||
            CurrentSelection() != original)
        {
            Error("Destination changed. Nothing was sent.");
            return false;
        }
        send(ChatAdapter.Command(destination, translation));
        return true;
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
        SaveCredits();
        Recorder?.Dispose();
        windows.RemoveAllWindows();
        if (M3.IsInitialized) M3.Dispose();
        http.Dispose();
    }
}

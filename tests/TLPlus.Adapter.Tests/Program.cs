using System.Reflection;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Party;
using Dalamud.Game.Command;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lumina.Text.ReadOnly;
using Newtonsoft.Json;
using TLPlus;
using TLPlus.Core;

static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}

// Test-only compatibility check against the actual pinned Dalamud manifest type.
if (args.Length == 1)
{
    var type = typeof(IDalamudPlugin).Assembly.GetType("Dalamud.Plugin.Internal.Types.PluginManifest", true)!;
    var feed = (Array)JsonConvert.DeserializeObject(File.ReadAllText(args[0]), type.MakeArrayType())!;
    var manifest = feed.GetValue(0)!;
    string? Field(string name) => type.GetProperty(name)!.GetValue(manifest)?.ToString();
    Check(feed.Length == 1 && Field("InternalName") == "TLPlus" && Field("DalamudApiLevel") == "15" &&
        Field("AssemblyVersion") == typeof(Plugin).Assembly.GetName().Version!.ToString() &&
        Field("DownloadLinkInstall")?.StartsWith("https://") == true &&
        Field("DownloadLinkUpdate") == Field("DownloadLinkInstall"), "Dalamud custom repository manifest");
    Console.WriteLine("Feed parsed by the Dalamud API 15 manifest type.");
}

var options = new Settings { Enabled = true, ProtectedKey = [1, 2, 3] };
Check(JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(options))?.Translation ==
    new TranslationSettings(), "settings round-trip");
var originalSettings = JsonConvert.DeserializeObject<Settings>(
    """{"Translation":{"Party":true,"Say":false,"Destination":0,"ReadLanguage":"English","WriteLanguage":"Japanese","Model":"gpt-4.1-mini","IncomingSource":"Japanese"}}""");
Check(originalSettings?.Translation == new TranslationSettings(), "upgrade keeps Party and CWLS defaults");
for (int slot = 1; slot <= 8; slot++)
{
    var channel = Enum.Parse<ChatChannel>($"Cwls{slot}");
    var kind = Enum.Parse<XivChatType>($"CrossLinkShell{slot}");
    Check(ChatAdapter.Channel(kind) == channel && ChatAdapter.Command(channel, "hello") == $"/cwlinkshell{slot} hello",
        $"incoming and outgoing slot {slot}");
    Check(!options.Translation.ListensTo(channel), "CWLS is opt-in");
    var selected = new TranslationSettings(Party: false, Destination: channel, IncomingCwls: (byte)(1 << (slot - 1)));
    Check(Enum.GetValues<ChatChannel>().Where(selected.ListensTo).Single() == channel, "independent subscriptions");
    Check(JsonConvert.DeserializeObject<TranslationSettings>(JsonConvert.SerializeObject(selected)) == selected,
        "CWLS settings round-trip");
}
Check(ChatAdapter.Channel(XivChatType.Ls1) == ChatChannel.Ls1 &&
    !options.Translation.ListensTo(ChatChannel.Ls1), "regular linkshells stay excluded by default");
foreach (var kind in new[] { "Say", "Yell", "Shout", "Alliance", "Party", "CrossParty",
    "FreeCompany", "NoviceNetwork", "PvPTeam", "CustomEmote", "StandardEmote" }
    .Concat(Enumerable.Range(1, 8).SelectMany(i => new[] { $"Ls{i}", $"CrossLinkShell{i}" })))
{
    var channel = ChatAdapter.Channel(Enum.Parse<XivChatType>(kind));
    Check(channel != null && new TranslationSettings(Scope: IncomingScope.AllPlayers).ListensTo(channel.Value),
        $"broad player coverage for {kind}");
}
Check(ChatAdapter.Channel(XivChatType.TellOutgoing) == null && ChatAdapter.Channel(XivChatType.GmTell) == null,
    "outgoing and GM tells excluded");
Check(Enum.GetValues<ChatChannel>().Count(c => c.CanSend()) == 10, "outgoing list remains fixed");
if (OperatingSystem.IsWindows())
{
    var protectedSettings = new Settings { ProtectedKey = Settings.Protect("sample-key") };
    Check(protectedSettings.ReadKey() == "sample-key" &&
        !JsonConvert.SerializeObject(protectedSettings).Contains("sample-key"), "DPAPI round-trip");
}

var local = new List<string>();
var errors = new List<string>();
var sent = new List<string>();
int partyLength = 2;
long partyId = 42;
ulong member = 2;
var first = Mock.Of<IPartyMember>((_, _) => 1UL);
var second = Mock.Of<IPartyMember>((_, _) => member);
var party = Mock.Of<IPartyList>((method, args) => method switch
{
    "get_Length" => partyLength,
    "get_PartyId" => partyId,
    "get_Item" => (int)args[0]! == 0 ? first : second,
    _ => throw new Exception(method)
});
var player = Mock.Of<IPlayerState>((method, _) => method switch
{
    "get_ContentId" => 1UL,
    "get_CharacterName" => "My Name",
    "get_IsLoaded" => true,
    "get_CurrentWorld" => new Lumina.Excel.RowRef<Lumina.Excel.Sheets.World>(),
    _ => throw new Exception(method)
});
var client = Mock.Of<IClientState>((method, _) => method == "get_IsLoggedIn" ? true : 1u);
Action? openMain = null;
var ui = Mock.Of<IUiBuilder>((method, args) =>
{
    if (method == "add_OpenMainUi") openMain += (Action)args[0]!;
    if (method == "remove_OpenMainUi") openMain -= (Action)args[0]!;
    return null;
});
var plugin = Mock.Of<IDalamudPluginInterface>((method, _) => method == "get_UiBuilder" ? ui : options);
CommandInfo? command = null;
bool collision = false;
int removes = 0;
var commands = Mock.Of<ICommandManager>((method, args) =>
{
    Check((string)args[0]! == "/tl", "command name");
    if (method == "RemoveHandler") { removes++; return true; }
    if (collision) return false;
    command = (CommandInfo)args[1]!;
    return true;
});
IFramework.OnUpdateDelegate? tick = null;
var framework = Mock.Of<IFramework>((method, args) =>
{
    if (method == "get_IsInFrameworkUpdateThread") return true;
    if (method == "add_Update") tick += (IFramework.OnUpdateDelegate)args[0]!;
    if (method == "remove_Update") tick -= (IFramework.OnUpdateDelegate)args[0]!;
    return null;
});
IChatGui.OnHandleableChatMessageDelegate? before = null;
IChatGui.OnChatMessageDelegate? receive = null;
var chat = Mock.Of<IChatGui>((method, args) =>
{
    switch (method)
    {
        case "add_CheckMessageHandled": before += (IChatGui.OnHandleableChatMessageDelegate)args[0]!; break;
        case "add_ChatMessageUnhandled": receive += (IChatGui.OnChatMessageDelegate)args[0]!; break;
        case "remove_CheckMessageHandled": before -= (IChatGui.OnHandleableChatMessageDelegate)args[0]!; break;
        case "remove_ChatMessageUnhandled": receive -= (IChatGui.OnChatMessageDelegate)args[0]!; break;
        case "Print": local.Add((string)args[0]!); break;
        case "PrintError": errors.Add((string)args[0]!); break;
        default: throw new Exception(method);
    }
    return null;
});

void Incoming(XivChatType kind, string name = "Other Player", XivChatRelationKind relation = XivChatRelationKind.PartyMember,
    string body = "軽減", bool suppressed = false)
{
    var line = Mock.Of<IHandleableChatMessage>((method, _) => method switch
    {
        "get_LogKind" => kind,
        "get_SourceKind" => relation,
        "get_IsHandled" => false,
        "get_Sender" => name == "" ? new SeString(new TextPayload("")) : new SeString(new PlayerPayload(name, 1)),
        "get_Message" => new SeString(new TextPayload(body)),
        _ => throw new Exception("Unexpected chat access or mutation: " + method)
    });
    before!(line);
    if (!suppressed) receive!(line);
}

async Task Pump(Func<bool> done)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    while (!done())
    {
        tick!(framework);
        await Task.Delay(3, timeout.Token);
    }
}

using (new Plugin(plugin, commands, framework, chat, player, party, client, Mock.Of<IGameGui>((_, _) => null)))
{
    // Load the real entry point without ever invoking the native send path.
    Check(command != null && openMain != null, "production plugin registers main UI");
    openMain!();
}
Check(removes == 1 && receive == null && before == null && tick == null && openMain == null, "production plugin unloads");
removes = 0;
var model = new Translator();
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, model))
{
    Check(command != null && tick != null && receive != null, "registration");
    Incoming(XivChatType.TellIncoming, "Tell Sender");
    Incoming(XivChatType.Say, "Say Sender");
    Incoming(XivChatType.SystemMessage, "System Sender");
    Incoming(XivChatType.Echo, "Echo Sender");
    Incoming(XivChatType.Party, "My Name");
    Incoming(XivChatType.Party, "Local Player", XivChatRelationKind.LocalPlayer);
    Incoming(XivChatType.Party, "A Companion", XivChatRelationKind.PetOrCompanion);
    Incoming(XivChatType.Party, "An NPC", XivChatRelationKind.FriendlyNpc);
    tick!(framework);
    Incoming(XivChatType.Party, relation: XivChatRelationKind.None);
    await Pump(() => local.Count == 1);
    Check(local.Single() == "[TL+][Party] Other Player: Mitigation" && sent.Count == 0 &&
        model.Count == 1 && model.Last?.Context.Count == 0, "local-only, player filters and deduplication");

    command!.Handler("/tl", "hello");
    await Pump(() => sent.Count == 1);
    Check(sent.Single() == "/party こんにちは" && model.Last?.Context.SequenceEqual(["軽減"]) == true,
        "exactly one party command, no speaker in context");

    command.Handler("/tl", "cancel");
    await Pump(() => model.Count == 3);
    member = 3;
    tick(framework);
    Check(errors.Last().Contains("cancelled") && sent.Count == 1, "roster changed during translation");

    command.Handler("/tl", "cancel again");
    partyId++;
    tick(framework);
    Check(errors.Count == 2 && sent.Count == 1, "party ID changed");
    partyId = 0;
    command.Handler("/tl", "no party");
    Check(errors.Last().Contains("verify Party") && errors.Last().Contains("CWLS") && sent.Count == 1,
        "unknown party fails closed with a destination hint");
}
Check(receive == null && before == null && tick == null && removes == 1, "unsubscribe on unload");
collision = true;
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, model))
    Check(errors.Last().Contains("already registered"), "command collision");
Check(removes == 1, "leave other plugin command alone");
collision = false;
partyLength = 0;
options.Translation = new(Destination: ChatChannel.Cwls8, IncomingCwls: 1);
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, model))
{
    command!.Handler("/tl", "hello");
    await Pump(() => sent.Count == 2);
    Check(sent.Last() == "/cwlinkshell8 こんにちは" && model.Last?.Context.Count == 0, "solo CWLS submission");
    Incoming(XivChatType.CrossLinkShell8, "Other Player", XivChatRelationKind.OtherPlayer);
    Incoming(XivChatType.CrossLinkShell1, "My Name", XivChatRelationKind.None);
    Incoming(XivChatType.CrossLinkShell1, "Other Player", XivChatRelationKind.None);
    await Pump(() => local.Count == 2);
    Check(local.Last() == "[TL+][CWLS 1] Other Player: Mitigation" && sent.Count == 2 &&
        model.Count == 5, "CWLS reception is independent of destination, excludes own echoes and stays local");

    command.Handler("/tl", "cancel");
    options.Translation = new(Destination: ChatChannel.Cwls2);
    await Pump(() => errors.Last().Contains("Destination changed"));
    Check(sent.Count == 2, "no fallback or redirection if CWLS destination changes");
}
options.Translation = new(Destination: ChatChannel.Say);
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, model))
{
    int count = model.Count;
    command!.Handler("/tl", " --where ");
    Check(local.Last().Contains("Say (public"), "show explicit public destination");
    command.Handler("/tl", "--where typo");
    Check(errors.Last().Contains("Unknown option"), "options fail closed");
    options.Translation = new(Destination: (ChatChannel)999);
    command.Handler("/tl", "hello");
    tick!(framework);
    Check(errors.Last().Contains("Invalid destination") && model.Count == count && sent.Count == 2,
        "status, unknown options and invalid config never translate or send");
}
Check(ChatAdapter.Command(ChatChannel.Say, "hello") == "/say hello", "fixed public destination");
string? panel = "[12:00]Other Player: 軽減";
int reads = 0;
var broad = new Translator();
options.Translation = new(IncomingSource: "English", Party: false, Scope: IncomingScope.General);
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, broad,
    () => { reads++; return panel; }))
{
    foreach (var text in new[] { "You use Prudent Touch ➜ Success!", "Quality increases by 951.",
        "Durability decreases by 5.", "D1 D2 MT", "testtlplugin", "・ー！", "www", "[TL+][Party] A: 軽減" })
        Incoming(XivChatType.Crafting, "日本語", body: text);
    Incoming(XivChatType.FreeCompany, "My Name");
    Incoming(XivChatType.TellIncoming);
    Incoming(XivChatType.TellOutgoing);
    Incoming(XivChatType.Echo);
    Check(reads == 0, "non-Japanese bodies, tells, own messages and local output never read the panel");
    Incoming(XivChatType.Ls2);
    Incoming(XivChatType.Shout, body: "非表示", suppressed: true);
    panel += "\r[12:01]Other Player: 非表示\r[12:02]Other Player: 強い軽減";
    tick!(framework);
    Check(broad.Count == 0, "old lines, suffixes and plugin-suppressed events do not match");
    Incoming(XivChatType.FreeCompany, body: "MT よろしく");
    panel += "\r[12:03]Other Player: MT よろ\n    しく";
    int prior = local.Count;
    await Pump(() => local.Count > prior);
    Check(broad.Count == 1 && broad.Last?.Text == "MT よろしく" && broad.Last.SourceLanguage == "Japanese" &&
        broad.Last.Context.Count == 0 && local.Last().Contains("[FC]"), "General confirms a wrapped mixed line");
    Incoming(XivChatType.SystemMessage, "", XivChatRelationKind.None, "完了しました");
    panel += "\r[12:04]完了しました";
    await Pump(() => broad.Count == 2 && local.Last().Contains("[Game]"));
    Check(broad.Last?.Text == "完了しました", "visible senderless game line");
    panel = null;
    Incoming(XivChatType.NPCDialogue, "NPC", XivChatRelationKind.FriendlyNpc, "こんばんは");
    panel = "NPC: こんばんは";
    tick(framework);
    Check(broad.Count == 2 && sent.Count == 2, "missing panel fails closed");
}
options.Translation = new(Scope: IncomingScope.AllPlayers, IncludeTells: true, AdditionalContext: true,
    Destination: ChatChannel.Tell);
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, broad))
{
    Incoming(XivChatType.SystemMessage);
    Incoming(XivChatType.TellIncoming, body: "こんにちは");
    await Pump(() => broad.Count == 3 && local.Last().Contains("[Tell]"));
    Check(broad.Last?.Text == "こんにちは" && broad.Last.Context.Count == 0, "private opt-in, no context");
    command!.Handler("/tl", "hello");
    Check(errors.Last().Contains("Invalid destination") && sent.Count == 2, "receive-only routes cannot send");
}
// The native panel uses bare CR between different messages. A soft wrap
// comes from a newline payload, which Lumina expands to the host's line ending.
string nativeWrap = new ReadOnlySeStringSpan(new SeString(NewLinePayload.Payload).Encode()).ExtractText();
Check(nativeWrap == Environment.NewLine, "native wrap uses platform newline");
var longModel = new Translator();
panel = "[CWLS1]<Other Player> 以前の内容";
options.Translation = new(Scope: IncomingScope.General);
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, longModel, () => panel))
{
    // Two neighboring messages cannot prove the visibility of a hidden line.
    Incoming(XivChatType.CrossLinkShell1, body: "見えない発言");
    panel += "\r[CWLS1]<Other Player> 見えない\r発言";
    const string mixed = "この長いタイトルには日本語だけでなく英語のsecondlifeとローマ字も含まれています。"
        + "表示された文章が何行に折り返されても同じメッセージとして読めるか確認しています。正しく表示されていますか？";
    const string japanese = "星空を見上げながら、次にどこへ向かおうかと考えていました。 ～山を越えて海沿いの小さな村まで行きたいのですが、"
        + "この道をまっすぐ進んだら夕方までには着けるのでしょうか？～";
    int prior = local.Count;
    Incoming(XivChatType.CrossLinkShell1, body: mixed);
    panel += "\r[CWLS1]<Other Player> " + string.Join("\r\n    ", mixed.Chunk(19).Select(chars => new string(chars)));
    Incoming(XivChatType.CrossLinkShell1, body: japanese);
    panel += "\r[CWLS1]<Other Player> " + string.Join(nativeWrap + "   ", japanese.Chunk(16).Select(chars => new string(chars)));
    await Pump(() => local.Count == prior + 1);
    Check(longModel.Last?.Text == mixed && longModel.Last.Context.Count == 0, "Windows wraps match, real message boundaries stay separate");
    await Pump(() => local.Count == prior + 2);
    Check(longModel.Last?.Text == japanese && longModel.Count == 2 && sent.Count == 2 &&
        local.TakeLast(2).All(s => s.StartsWith("[TL+][CWLS 1] Other Player: ")),
        "two back-to-back multi-wrap CWLS bodies translated intact and only locally");
}
Check(before == null && receive == null, "both chat hooks removed");
Console.WriteLine("Dalamud adapter tests passed with simulated services and chat submission.");

sealed class Translator : ITranslator
{
    public int Count;
    public TranslationRequest? Last;
    public Task<string> TranslateAsync(TranslationRequest request, CancellationToken ct)
    {
        Last = request;
        Interlocked.Increment(ref Count);
        return Task.FromResult(request.Direction == Direction.Incoming
            ? request.Text.StartsWith("MT ") ? "MT hello" : "Mitigation" : "こんにちは");
    }
}

class Mock : DispatchProxy
{
    private Func<string, object?[], object?> invoke = null!;
    public static T Of<T>(Func<string, object?[], object?> invoke) where T : class
    {
        var value = Create<T, Mock>();
        ((Mock)(object)value).invoke = invoke;
        return value;
    }
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => invoke(targetMethod!.Name, args!);
}

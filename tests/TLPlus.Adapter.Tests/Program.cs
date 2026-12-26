using System.Collections.Concurrent;
using System.Reflection;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Party;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.ContextMenu;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using Lumina.Text.ReadOnly;
using Newtonsoft.Json;
using TLPlus;
using TLPlus.Core;

static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}

if (args is ["--language-benchmark"])
{
    LanguageBenchmark.Run();
    return;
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
    """{"Translation":{"Party":true,"Say":false,"Destination":9,"ReadLanguage":"English","WriteLanguage":"Japanese","Model":"gpt-4.1-mini","IncomingSource":"Japanese"}}""");
Check(originalSettings?.Translation == new TranslationSettings(), "upgrade keeps incoming defaults and ignores the old CWLS 8 destination");
Check(!JsonConvert.SerializeObject(originalSettings).Contains("Destination"), "no persisted route");
var upgraded = JsonConvert.DeserializeObject<Settings>(
    """{"Enabled":true,"ProtectedKey":"AQID","Translation":{"Destination":1,"Scope":1,"Model":"gpt-4.1","IncomingCwls":3}}""");
Check(upgraded is { Enabled: true, ProtectedKey: [1, 2, 3] } &&
    upgraded.Translation == new TranslationSettings(Model: "gpt-4.1", Scope: IncomingScope.General, IncomingCwls: 3),
    "migration preserves General mode, subscriptions, model and protected key");

var preferences = new LanguageEditor(null);
preferences.SelectSection(-1);
Check(!preferences.ShowingDictionary, "library opens on booklets");
preferences.SelectSection(1);
for (int frame = 0; frame < 60; frame++) preferences.SelectSection(-1);
Check(preferences.ShowingDictionary &&
    LanguageEditor.Filter(preferences.Draft, preferences.ShowingDictionary, "", 0, 0, 0)
        .SequenceEqual(LanguageDefaults.Dictionary), "dictionary stays open and shows the built-ins after the click");
preferences.SelectSection(0);
preferences.SelectSection(-1);
Check(!preferences.ShowingDictionary && preferences.Save() == null, "return to booklets without editing language data");
preferences.SelectSection(1);
preferences.ShowLibrary();
Check(!preferences.ShowingDictionary, "/tl glossary returns to the library");
var originalTerm = LanguageDefaults.All["arms"];
var addedTerm = new LanguageRule(Guid.NewGuid().ToString("N"), "仕掛け|固定技", "static strategy");
var duplicateTerm = addedTerm with { Id = Guid.NewGuid().ToString("N") };
Check(preferences.Apply(originalTerm with { Meaning = "different name" }) &&
    preferences.Apply(addedTerm) && preferences.Draft.Overlaps(duplicateTerm).Single().Kind == OverlapKind.Identical &&
    preferences.Apply(duplicateTerm) && preferences.Draft.Overlaps(duplicateTerm).Single().Rule == addedTerm &&
    preferences.Restore(duplicateTerm), "edit, warn about duplicate aliases, save and delete independently");
var languageSettings = new Settings { LanguageData = preferences.Save(), ProtectedKey = [4, 5, 6] };
var savedLanguage = JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(languageSettings))!;
var reopenedDraft = new LanguageEditor(savedLanguage.LanguageData);
Check(savedLanguage.ProtectedKey!.SequenceEqual(new byte[] { 4, 5, 6 }) &&
    LanguageEditor.Filter(reopenedDraft.Draft, false, "固定技", 3, 0, 0).Single() == addedTerm &&
    LanguageEditor.Filter(reopenedDraft.Draft, false, "DIFFERENT", 2, 0, 0).Single().Id == "arms",
    "persisted draft and editor filters");
Check(reopenedDraft.Restore(originalTerm) && reopenedDraft.Restore(addedTerm) && reopenedDraft.Save() == null &&
    new LanguageEditor(savedLanguage.LanguageData).Draft.Rules.Contains(addedTerm), "restore one, delete and cancel isolation");
Check(new LanguageEditor("{bad json").Save() == "{bad json", "malformed language storage survives other edits");
var picker = new OpenAiModelPicker(options.Translation.Model);
Check(picker.Labels[picker.Index] == "GPT-4.1 mini", "default model is selected");
picker.Index = Array.IndexOf(picker.Labels, "GPT-5.4 mini");
Check(picker.Index >= 0 && picker.ModelId == "gpt-5.4-mini", "model label maps to the API ID");
var priced = new OpenAiModelPicker(null);
for (int i = 0; i < priced.Labels.Length; i++)
{
    priced.Index = i;
    Check(CreditMeter.HasPrices(priced.ModelId), "missing credit rates for " + priced.ModelId);
}
Check(SettingsWindow.TryBalance(" 5.01 ", out var amount) && amount == 5.01m &&
    SettingsWindow.TryBalance("0", out _) && !SettingsWindow.TryBalance("-1", out _) &&
    !SettingsWindow.TryBalance("1,23", out _) && !SettingsWindow.TryBalance("NaN", out _), "USD balance validation");
var reopened = new OpenAiModelPicker(picker.ModelId);
Check(reopened.Index == picker.Index, "reopening restores the selected model");
foreach (var id in new[] { "gpt-6-luna", "gpt-6-sol", "gpt-6-astra", "gpt-6.1-terra",
    "gpt-6.1-sol", "gpt-6.2-sol", "gpt-6.2-astra", "gpt-6.3-astra" })
{
    var selectedModel = new OpenAiModelPicker(id);
    Check(selectedModel.Index < picker.Labels.Length && selectedModel.ModelId == id &&
        selectedModel.Labels[selectedModel.Index].StartsWith("GPT-6", StringComparison.Ordinal),
        $"saved {id} resolves to a built-in dropdown choice");
}
var legacy = new OpenAiModelPicker("gpt-4.1-mini-2025-04-14");
Check(legacy.ModelId == "gpt-4.1-mini-2025-04-14", "preserve unlisted saved model IDs");
legacy.Index = Array.IndexOf(legacy.Labels, "GPT-4.1");
Check(legacy.Index >= 0 && legacy.ModelId == "gpt-4.1", "replace an unlisted model with a listed one");

Check(new ChatSelection(1, 1, -2).Resolve(out _) == ChatChannel.Say &&
    new ChatSelection(2, 2, -2).Resolve(out _) == ChatChannel.Party, "native Say and Party IDs");
foreach (var invalid in new ChatSelection[] {
    default, new(17, 17, -2), new(18, 18, -2), new(3, 3, -2), new(6, 6, -2), new(19, 19, -2), new(999, 999, -2),
    new(1, 2, -2), new(1, 1, 2), new(1, 1, 0), new(2, 2, -1), new(2, 2, -3),
    new(2, 2, 2), new(1, 1, -2, true), new(0, 0, -2),
    new(9, 9, -2), new(9, 9, -2, CwlsName: "Invitation"), new(9, 9, -2, Membership: 1) })
    Check(invalid.Resolve(out var error) == null && error != null, "ambiguous or unsupported channel blocked");
for (int slot = 1; slot <= 8; slot++)
{
    var channel = Enum.Parse<ChatChannel>($"Cwls{slot}");
    Check(new ChatSelection(slot + 8, slot + 8, -2, CwlsName: "Example", Membership: 1).Resolve(out _) == channel,
        $"native CWLS {slot} selection");
    var kind = Enum.Parse<XivChatType>($"CrossLinkShell{slot}");
    Check(ChatAdapter.Channel(kind) == channel && ChatAdapter.Command(channel, "hello") == $"/cwlinkshell{slot} hello",
        $"incoming and outgoing slot {slot}");
    Check(!options.Translation.ListensTo(channel), "CWLS is opt-in");
    var selected = new TranslationSettings(Party: false, IncomingCwls: (byte)(1 << (slot - 1)));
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
var entries = new List<XivChatEntry>();
Action? afterPrint = null;
var errors = new List<string>();
var sent = new List<string>();
int partyLength = 2;
long partyId = 42;
ulong member = 2;
ulong character = 1;
uint territory = 1;
bool loggedIn = true;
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
    "get_ContentId" => character,
    "get_CharacterName" => "My Name",
    "get_IsLoaded" => true,
    "get_CurrentWorld" => new Lumina.Excel.RowRef<Lumina.Excel.Sheets.World>(),
    _ => throw new Exception(method)
});
var client = Mock.Of<IClientState>((method, _) => method switch
{
    "get_IsLoggedIn" => loggedIn,
    "get_TerritoryType" => territory,
    _ => 1u
});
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
        case "Print" when args[0] is XivChatEntry entry:
            entries.Add(entry);
            local.Add($"{entry.Name.TextValue}: {entry.Message.TextValue}");
            afterPrint?.Invoke();
            break;
        case "Print": local.Add((string)args[0]!); break;
        case "PrintError": errors.Add((string)args[0]!); break;
        default: throw new Exception(method);
    }
    return null;
});

void Incoming(XivChatType kind, string name = "Other Player", XivChatRelationKind relation = XivChatRelationKind.PartyMember,
    string body = "軽減", bool suppressed = false, SeString? richText = null)
{
    var line = Mock.Of<IHandleableChatMessage>((method, _) => method switch
    {
        "get_LogKind" => kind,
        "get_SourceKind" => relation,
        "get_IsHandled" => false,
        "get_Sender" => name == "" ? new SeString(new TextPayload("")) : new SeString(new PlayerPayload(name, 1)),
        "get_Message" => richText ?? new SeString(new TextPayload(body)),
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

IContextMenu.OnMenuOpenedDelegate? opened = null;
var menus = Mock.Of<IContextMenu>((method, args) =>
{
    if (method == "add_OnMenuOpened") opened += (IContextMenu.OnMenuOpenedDelegate)args[0]!;
    if (method == "remove_OnMenuOpened") opened -= (IContextMenu.OnMenuOpenedDelegate)args[0]!;
    return null;
});

using (new Plugin(plugin, commands, framework, chat, player, party, client, Mock.Of<IGameGui>((_, _) => null),
    Mock.Of<ICondition>((_, _) => false), menus, Mock.Of<IDutyState>((_, _) => null)))
{
    // Load the real entry point without ever invoking the native send path.
    Check(command != null && openMain != null && opened != null, "production plugin registers main UI");
    openMain!();
}
Check(removes == 1 && receive == null && before == null && tick == null && openMain == null && opened == null, "production plugin unloads");
removes = 0;
var model = new Translator();
ChatSelection? selectedChat = new(2, 2, -2);
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, model, readSelection: () => selectedChat))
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
    Check(entries.Single().Type == XivChatType.Party && entries.Single().Silent &&
        local.Single() == "[TL+] Other Player: Mitigation" && sent.Count == 0 &&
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
    Check(errors.Last().Contains("verify Party ID") && errors.Last().Contains("Nothing was sent") && sent.Count == 1,
        "unknown regular party fails closed with a verification hint");
}
Check(receive == null && before == null && tick == null && removes == 1, "unsubscribe on unload");
collision = true;
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, model, readSelection: () => selectedChat))
    Check(errors.Last().Contains("already registered"), "command collision");
Check(removes == 1, "leave other plugin command alone");
collision = false;
partyLength = 0;
var cwls = new ChatSelection(16, 16, -2, CwlsName: "Test", Foundation: 123, Membership: 1);
selectedChat = cwls;
options.Translation = new(IncomingCwls: 1);
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, model, readSelection: () => selectedChat))
{
    command!.Handler("/tl", "hello");
    await Pump(() => sent.Count == 2);
    Check(sent.Last() == "/cwlinkshell8 こんにちは" && model.Last?.Context.Count == 0, "solo CWLS submission");
    Incoming(XivChatType.CrossLinkShell8, "Other Player", XivChatRelationKind.OtherPlayer);
    Incoming(XivChatType.CrossLinkShell1, "My Name", XivChatRelationKind.None);
    Incoming(XivChatType.CrossLinkShell1, "Other Player", XivChatRelationKind.None);
    await Pump(() => local.Count == 2);
    Check(entries.Last().Type == XivChatType.CrossLinkShell1 &&
        local.Last() == "[TL+] Other Player: Mitigation" && sent.Count == 2 &&
        model.Count == 5, "CWLS reception is independent of destination, excludes own echoes and stays local");

    command.Handler("/tl", "cancel");
    selectedChat = new(10, 10, -2, CwlsName: "Other", Membership: 1);
    command.Handler("/tl", "second");
    Check(errors.Last().Contains("pending"), "second command cannot replace original target");
    tick!(framework);
    Check(errors.Last().Contains("cancelled") && sent.Count == 2 && model.Count == 5,
        "queued channel switch cancels before API call");
    selectedChat = cwls;
    command.Handler("/tl", "original");
    selectedChat = cwls with { Foundation = 456 };
    tick(framework);
    Check(errors.Last().Contains("cancelled") && sent.Count == 2 && model.Count == 5,
        "different linkshell in same slot cancels");
    selectedChat = new(1, 1, -2);
    command.Handler("/tl", "hello");
    await Pump(() => sent.Count == 3);
    Check(sent.Last() == "/say こんにちは" && model.Count == 6, "new command follows selection without saved settings");
}
options.Translation = new();
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, model, readSelection: () => selectedChat))
{
    int count = model.Count;
    command!.Handler("/tl", " --where ");
    Check(local.Last().Contains("Say (public"), "show explicit public destination");
    command.Handler("/tl", "--where typo");
    Check(errors.Last().Contains("Unknown option"), "options fail closed");
    selectedChat = null;
    command.Handler("/tl", "hello");
    tick!(framework);
    Check(errors.Last().Contains("Nothing was sent") && model.Count == count && sent.Count == 3,
        "status, unknown options and unavailable selection never translate or send");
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
        broad.Last.Context.Count == 0 && entries.Last().Type == XivChatType.FreeCompany, "General confirms a wrapped mixed line");
    Incoming(XivChatType.SystemMessage, "", XivChatRelationKind.None, "完了しました");
    panel += "\r[12:04]完了しました";
    await Pump(() => broad.Count == 2 && local.Last().Contains("[Game]"));
    Check(broad.Last?.Text == "完了しました", "visible senderless game line");
    panel = null;
    Incoming(XivChatType.NPCDialogue, "NPC", XivChatRelationKind.FriendlyNpc, "こんばんは");
    panel = "NPC: こんばんは";
    tick(framework);
    Check(broad.Count == 2 && sent.Count == 3, "missing panel fails closed");
}
options.Translation = new(Scope: IncomingScope.AllPlayers, IncludeTells: true, AdditionalContext: true);
selectedChat = new(0, 0, -2);
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, broad, readSelection: () => selectedChat))
{
    Incoming(XivChatType.SystemMessage);
    Incoming(XivChatType.TellIncoming, body: "こんにちは");
    await Pump(() => broad.Count == 3 && entries.Last().Type == XivChatType.TellIncoming);
    Check(broad.Last?.Text == "こんにちは" && broad.Last.Context.Count == 0, "private opt-in, no context");
    command!.Handler("/tl", "hello");
    Check(errors.Last().Contains("Nothing was sent") && sent.Count == 3, "receive-only routes cannot send");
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
    await Pump(() => local.Count == prior + 2);
    Check(longModel.Requests.Single(r => r.Text == mixed).Context.Count == 0,
        "Windows wraps match, real message boundaries stay separate");
    Check(longModel.Requests.Any(r => r.Text == japanese) && longModel.Count == 2 && sent.Count == 3 &&
        entries.TakeLast(2).All(e => e.Type == XivChatType.CrossLinkShell1 &&
            e.Name.TextValue == "[TL+] Other Player" && e.Message.TextValue == "Mitigation"),
        "two back-to-back multi-wrap CWLS bodies translated intact and only locally");
}
// Simulate a translator that completes successfully even after cancellation.
options.Translation = new(IncomingCwls: 0x80);
var slow = new Translator { Gate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
selectedChat = cwls;
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, slow,
    readSelection: () => selectedChat))
{
    command!.Handler("/tl", "--where");
    Check(local.Last().Contains("CWLS 8") && !local.Last().Contains("Test"), "preview only shows the slot");
    command.Handler("/tl", "slow");
    await Pump(() => slow.Count == 1);
    selectedChat = new(1, 1, -2);
    tick!(framework);
    Check(slow.Token.IsCancellationRequested && errors.Last().Contains("cancelled"), "active request cancelled");
    selectedChat = cwls;
    slow.Gate.SetResult("遅い");
    slow.Gate = null;
    Incoming(XivChatType.CrossLinkShell8, body: "軽減");
    await Pump(() => local.Last().Contains("Mitigation"));
    Check(sent.Count == 3 && slow.Count == 2, "switching back cannot revive a result and incoming still works");
}
var lastMoment = new Translator();
bool changeAtSend = false;
int selectionReads = 0;
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, lastMoment,
    readSelection: () => changeAtSend && ++selectionReads > 1 ? new(1, 1, -2) : cwls))
{
    command!.Handler("/tl", "test");
    await Pump(() => sent.Count == 4);
    command.Handler("/tl", "test");
    changeAtSend = true;
    // A cache hit goes straight from the frame check to the final submission check.
    await Pump(() => { selectionReads = 0; return errors.Last().Contains("Destination changed"); });
    Check(sent.Count == 4 && lastMoment.Count == 1, "final channel check also protects cached messages");
}
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, lastMoment,
    readSelection: () => throw new InvalidOperationException("private data")))
{
    command!.Handler("/tl", "unavailable");
    Check(errors.Last().Contains("Cannot read") && !errors.Last().Contains("private data") &&
        lastMoment.Count == 1 && sent.Count == 4, "read failure blocks outgoing");
}
// Reproduce CWLS 2 with the idle shell state observed in game on API 15.
var regular = new ChatSelection(10, 10, -2, CwlsName: "Example", Membership: 1);
var routeModel = new Translator();
var routed = new List<string>();
selectedChat = regular;
using (new Plugin(plugin, commands, framework, chat, player, party, client, routed.Add, routeModel,
    readSelection: () => selectedChat))
{
    command!.Handler("/tl", "--where");
    Check(local.Last() == "[TL+] /tl → CWLS 2" && routeModel.Count == 0 && routed.Count == 0,
        "idle shell previews CWLS 2 locally");
    command.Handler("/tl", "hello");
    await Pump(() => routed.Count == 1);
    Check(routed.Single() == "/cwlinkshell2 こんにちは", "idle shell submits only to CWLS 2");
    command.Handler("/tl", "pending");
    selectedChat = regular with { Temporary = 10 };
    tick!(framework);
    Check(errors.Last().Contains("cancelled"), "entering a reply sequence cancels the queued message");
    foreach (var blocked in new[] { regular with { Temporary = 0 }, regular with { HasOverride = true } })
    {
        selectedChat = blocked;
        command.Handler("/tl", "blocked");
        tick(framework);
        Check(errors.Last().Contains("Nothing was sent") && routeModel.Count == 1 && routed.Count == 1,
            "temporary state blocks translation and delivery");
    }
}
// Party Finder outside a duty can leave IPartyList empty. Populate only the API 15
// cross-world structure and keep a different alliance group at index zero.
var pf = new InfoProxyCrossRealm { GroupCount = 2, LocalPlayerGroupIndex = 1 };
pf.CrossRealmGroups[0].GroupMemberCount = 2;
pf.CrossRealmGroups[0].GroupMembers[0].ContentId = 7;
pf.CrossRealmGroups[0].GroupMembers[1].ContentId = 8;
pf.CrossRealmGroups[1].GroupMemberCount = 2;
pf.CrossRealmGroups[1].GroupMembers[0].ContentId = 2;
pf.CrossRealmGroups[1].GroupMembers[1].ContentId = 1;
bool crossWorld = true;
PartyRoster ReadRoster() => crossWorld ? PartyRoster.CrossWorld(ref pf, party.PartyId) : PartyRoster.Regular(party);
Check(party.Length == 0 && party.PartyId == 0 && ReadRoster().Error(1) == null, "PF without a regular roster");
var partyModel = new Translator();
var partySends = new List<string>();
options.Translation = new(Scope: IncomingScope.General);
using (new Plugin(plugin, commands, framework, chat, player, party, client, partySends.Add, partyModel,
    readSelection: () => new ChatSelection(2, 2, -2), readParty: ReadRoster))
{
    int prior = local.Count;
    command!.Handler("/tl", "--where");
    Check(local.Count == prior + 1 && local.Last() == "[TL+] /tl → Party" && partyModel.Count == 0,
        "PF preview is local and ignores the incoming General setting");
    command.Handler("/tl", "hello");
    await Pump(() => partySends.Count == 1);
    Check(partySends.Single() == "/party こんにちは", "PF sends to Party exactly once");

    partyModel.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    command.Handler("/tl", "pending");
    await Pump(() => partyModel.Count == 2);
    pf.CrossRealmGroups[1].GroupMembers[0].ContentId = 3;
    tick!(framework);
    Check(partyModel.Token.IsCancellationRequested && errors.Last().Contains("cancelled"),
        "PF member replacement cancels a pending translation");
    partyModel.Gate.SetResult("遅い");
    partyModel.Gate = null;

    void Blocked(string reason)
    {
        int priorErrors = errors.Count;
        command.Handler("/tl", "--where");
        command.Handler("/tl", "blocked");
        tick(framework);
        Check(errors.Count == priorErrors + 2 && errors[^1] == errors[^2] && errors[^1].Contains("Nothing was sent") &&
            partyModel.Count == 2 && partySends.Count == 1, reason);
    }
    pf.LocalPlayerGroupIndex = 0;
    Blocked("another alliance group cannot receive a Party message");
    pf.LocalPlayerGroupIndex = 255;
    Blocked("out-of-bounds PF group");
    pf.LocalPlayerGroupIndex = 1;
    pf.CrossRealmGroups[1].GroupMemberCount = 9;
    Blocked("invalid PF member count");
    pf.CrossRealmGroups[1].GroupMemberCount = 2;
    pf.CrossRealmGroups[1].GroupMembers[0].ContentId = 0;
    Blocked("incomplete PF roster");
    pf.CrossRealmGroups[1].GroupMembers[0].ContentId = 1;
    Blocked("duplicate PF member");
    pf.CrossRealmGroups[1].GroupMembers[0].ContentId = 2;
    command.Handler("/tl", "leaving");
    crossWorld = false;
    tick(framework);
    Check(errors.Last().Contains("cancelled") && partySends.Count == 1, "leaving PF cancels queued send");
    Blocked("a stale PF roster cannot authorize solo Party chat");
}
// Supply real API 15 UI structs only for the duration of the menu-open event.
unsafe MenuItem? OpenMenu(string addonName, byte[] description)
{
    MenuItem? action = null;
    fixed (byte* body = description, name = "Test Leader"u8)
    {
        AtkTextNode leader = default;
        leader.NodeText.StringPtr = name;
        leader.NodeText.BufUsed = "Test Leader"u8.Length + 1;
        AddonLookingForGroupDetail addon = default;
        addon.PartyLeaderTextNode = &leader;
        addon.DescriptionString.StringPtr = body;
        addon.DescriptionString.BufUsed = description.Length + 1;
        nint address = (nint)(&addon);
        opened!(Mock.Of<IMenuOpenedArgs>((method, args) =>
        {
            if (method == "get_AddonName") return addonName;
            if (method == "get_AddonPtr") return address;
            if (method == "AddMenuItem" && action == null) { action = (MenuItem)args[0]!; return null; }
            throw new Exception(method);
        }));
    }
    return action;
}

var listingModel = new Translator();
options.Translation = new(Party: false, Scope: IncomingScope.General, ReadLanguage: "German");
int priorLocal = local.Count;
int priorEntries = entries.Count;
var clicked = Mock.Of<IMenuItemClickedArgs>((method, _) => throw new Exception(method));
MenuItem translate;
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, listingModel, contextMenu: menus))
{
    const string detail = "LookingForGroupDetail";
    byte[] description = new SeString(new TextPayload("募集"), NewLinePayload.Payload, new TextPayload("軽減")).Encode();
    Check(OpenMenu("LookingForGroup", description) == null && OpenMenu(detail, []) == null &&
        PartyFinderListing.Read(0) == null, "menu requires a nonempty PF detail");
    translate = OpenMenu(detail, description)!;
    tick!(framework);
    Check(translate.Name.TextValue == "Translate" && listingModel.Count == 0, "menu alone never translates");
    options.Enabled = false;
    translate.OnClicked!(clicked);
    tick(framework);
    Check(listingModel.Count == 0 && errors.Last().Contains("enable TL+"), "disabled plugin blocks PF requests");
    options.Enabled = true;
    Array.Clear(description);
    translate.OnClicked(clicked);
    await Pump(() => local.Count > priorLocal);
    Check(listingModel.Count == 1 && listingModel.Last is { Direction: Direction.Incoming, Text: "募集 軽減",
        SourceLanguage: "auto", TargetLanguage: "German", Context.Count: 0 } &&
        local.Last() == "[TL+][PF] Test Leader: 募集 軽減 || Mitigation" &&
        entries.Count == priorEntries && sent.Count == 4, "solo PF snapshot translated only to local chat");
}
translate.OnClicked!(clicked);
Check(opened == null && listingModel.Count == 1, "menu removed and stale click ignored on unload");

options.Translation = new(Scope: IncomingScope.AllPlayers);
partyLength = 2;
partyId = 99;
var colors = new Translator();
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, colors))
{
    foreach (var kind in new[] { XivChatType.CrossParty, XivChatType.Say, XivChatType.Alliance }
        .Concat(Enumerable.Range(1, 8).Select(i => Enum.Parse<XivChatType>($"CrossLinkShell{i}"))))
    {
        Incoming(kind, body: "離席します");
        tick!(framework);
        Check(entries.Last().Type == kind && entries.Last().Message.TextValue == "I'll be AFK." &&
            entries.Last().Silent, $"native {kind} color for local phrase");
        Incoming(kind, entries.Last().Name.TextValue, body: "日本語");
    }
    tick!(framework);
    Check(entries.Count == priorEntries + 11 && colors.Count == 0 && sent.Count == 4, "no recursive translation or send");
}
Check(before == null && receive == null, "both chat hooks removed");

// Several local results can be printed by one update. A change during the
// first game call invalidates the rest of the same frame's delivery queue.
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, colors))
{
    int prior = local.Count;
    Incoming(XivChatType.Party, body: "離席");
    Incoming(XivChatType.Party, body: "とんかつ");
    afterPrint = () => territory++;
    tick!(framework);
    afterPrint = null;
    tick(framework);
    Check(local.Count == prior + 1 && entries.Last().Message.TextValue == "I'll be AFK.",
        "zone change during a drain drops remaining results");
}

// Simultaneous visible lines must fit through the General tab prefilter too.
panel = "old";
var visible = new Translator();
options.Translation = new(Scope: IncomingScope.General);
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, visible, () => panel))
{
    int prior = entries.Count;
    for (int i = 0; i < 24; i++)
    {
        string body = $"発言{(char)('あ' + i)}";
        Incoming(XivChatType.Party, $"Member {i}", body: body);
        panel += $"\rMember {i}: {body}";
    }
    await Pump(() => entries.Count == prior + 24);
    Check(visible.Count == 24 && entries.Skip(prior).Select(e => e.Name.TextValue)
        .SequenceEqual(Enumerable.Range(0, 24).Select(i => $"[TL+] Member {i}")), "General burst in event order");
}
options.Translation = new(Scope: IncomingScope.AllPlayers);

// Each reset must drop active HTTP calls, a completed local line behind them,
// and remaining queued chat. A late success cannot reach the next session.
foreach (string change in new[] { "member", "party", "character", "zone", "logout", "settings", "unload" })
{
    int prior = local.Count, priorErrors = errors.Count, priorSends = sent.Count;
    var blocked = new Translator { Gate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
    using var instance = new Plugin(plugin, commands, framework, chat, player, party, client,
        sent.Add, blocked, readSelection: () => cwls, contextMenu: menus);
    foreach (string body in new[] { "軽減", "塔", "頭割り", "練習" }) Incoming(XivChatType.Party, body: body);
    Incoming(XivChatType.Party, body: "離席");
    Incoming(XivChatType.Party, body: "散開");
    await Pump(() => blocked.Count == 4);
    var staleTick = tick!;
    var staleCommand = command!;
    switch (change)
    {
        case "member": member++; break;
        case "party": partyId++; break;
        case "character": character++; break;
        case "zone": territory++; break;
        case "logout": loggedIn = false; break;
        case "settings": instance.Save(new Settings
        {
            Enabled = true, ProtectedKey = [1, 2, 3], Translation = new(ReadLanguage: "French")
        }); break;
        case "unload": instance.Dispose(); break;
    }
    staleTick(framework);
    Check(blocked.Calls.All(c => c.Token.IsCancellationRequested), $"all workers cancelled on {change}");
    character = 1;
    loggedIn = true;
    blocked.Gate.SetResult("Late");
    blocked.Gate = null;
    if (change == "unload")
    {
        staleCommand.Handler("/tl", "late");
        staleTick(framework);
        Check(tick == null && receive == null && before == null && opened == null && openMain == null &&
            blocked.Count == 4 && local.Count == prior, "unloaded callbacks inert");
    }
    else
    {
        Incoming(XivChatType.Party, body: "軽減");
        await Pump(() => blocked.Count == 5 && local.Count > prior);
        Check(blocked.Last!.Context.Count == 0 && blocked.Last.TargetLanguage == (change == "settings" ? "French" : "English")
            && local.Count == prior + 1 && entries.Last().Message.TextValue == "Mitigation" && blocked.Count == 5,
            $"new session isolated after {change}");
    }
    Check(sent.Count == priorSends && errors.Count == priorErrors, $"no stale send or notice after {change}");
}
// Saving only recording preferences must preserve active requests and cached routes.
Check(!originalSettings!.TranslationImprovementMode && !upgraded!.TranslationImprovementMode,
    "recording is off after upgrade");
var recordingConfig = Directory.CreateTempSubdirectory("TLPlusAdapter-");
try
{
    var saved = new Settings { Enabled = true, ProtectedKey = [1, 2, 3] };
    var recordingPlugin = Mock.Of<IDalamudPluginInterface>((method, parameters) =>
    {
        if (method == "get_UiBuilder") return ui;
        if (method == "get_ConfigDirectory") return recordingConfig;
        if (method == "SavePluginConfig") saved = (Settings)parameters[0]!;
        return saved;
    });
    Settings Toggle(bool on) => new()
    {
        Enabled = true, ProtectedKey = saved.ProtectedKey, TranslationImprovementMode = on
    };
    var gate = new Translator { Gate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
    var submissions = new List<string>();
    int routeChecks = 0;
    bool switchChannel = false;
    using var instance = new Plugin(recordingPlugin, commands, framework, chat, player, party, client,
        submissions.Add, gate, readSelection: () => switchChannel && ++routeChecks > 1 ? new(1, 1, -2) : cwls);
    command!.Handler("/tl", "prior");
    await Pump(() => gate.Count == 1);
    Check(instance.Recorder == null && !recordingConfig.EnumerateFileSystemInfos().Any(), "disabled zero writes");
    instance.Save(Toggle(true));
    Check(JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(saved))!.TranslationImprovementMode,
        "recording preference persists");
    var writer = instance.Recorder!;
    gate.Gate.SetResult("こんにちは");
    gate.Gate = null;
    await Pump(() => submissions.Count == 1);
    command.Handler("/tl", "prior");
    switchChannel = true;
    await Pump(() => { routeChecks = 0; return errors.Last().Contains("Destination changed"); });
    Check(submissions.Count == 1 && gate.Count == 1, "toggle kept pending command and cache");
    switchChannel = false;
    loggedIn = false;
    tick!(framework);
    await Pump(() => writer.Saved == 1);
    loggedIn = true;
    Incoming(XivChatType.Party, body: "離席");
    tick!(framework);
    instance.Save(Toggle(false));
    await writer.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    Check(writer.Saved == 2 && writer.Dropped == 0, "logout then disable drained records");
    Incoming(XivChatType.Party, body: "離席します");
    tick!(framework);
    instance.Save(Toggle(true));
    var onUnload = instance.Recorder!;
    Incoming(XivChatType.Party, body: "離席しますね");
    tick!(framework);
    instance.Dispose();
    await onUnload.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    Check(onUnload.Saved == 1, "plugin disposal flushes without another game tick");

    // A native listing payload contributes no text, but its visible label does.
    var link = new SeString(new TextPayload("募集です"),
        new PartyFinderPayload(3456789012, PartyFinderPayload.PartyFinderLinkType.NotSpecified),
        new TextPayload("\uE0BBLooking for Party (Example Hero)"), RawPayload.LinkTerminator);
    var linkModel = new Translator { Gate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
    linkModel.Gate.SetResult("Join Example Hero");
    saved.Translation = new(Scope: IncomingScope.AllPlayers);
    using (var links = new Plugin(recordingPlugin, commands, framework, chat, player, party, client,
        submissions.Add, linkModel))
    {
        var recording = links.Recorder!;
        int previous = entries.Count;
        Incoming(XivChatType.Shout, richText: link);
        await Pump(() => entries.Count > previous);
        Check(linkModel.Last!.Text == link.TextValue && link.TextValue.Contains("Example Hero") &&
            entries.Last().Message.TextValue == "Join Example Hero", "PF link remains intact in live translation");
        links.Dispose();
        await recording.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Check(recording.Saved == 1, "PF Shout recording saved");
    }
    var data = string.Join("\n", recordingConfig.EnumerateFiles("*.jsonl.gz", SearchOption.AllDirectories).Select(file =>
    {
        using var gzip = new System.IO.Compression.GZipStream(file.OpenRead(), System.IO.Compression.CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        return reader.ReadToEnd();
    }));
    Check(data.Contains("Join [player]") && data.Contains("\"redacted\":true") &&
        !data.Contains("Example Hero") && !data.Contains("3456789012"), "native PF identity excluded on disk");
    Check(data.Contains("\"outcome\":\"cancelled\"") && !data.Contains("\"outcome\":\"submitted\"") &&
        !data.Contains("Other Player") && !data.Contains("My Name") && !data.Contains("ProtectedKey"),
        "final delivery veto recorded without identities or protected credentials");
}
finally { recordingConfig.Delete(true); }
// Repeating the same manual read after a preference change must miss the old cache.
var choice = new Settings { Enabled = true, ProtectedKey = [7, 8, 9] };
var customPlugin = Mock.Of<IDalamudPluginInterface>((method, parameters) =>
{
    if (method == "get_UiBuilder") return ui;
    if (method == "SavePluginConfig") choice = (Settings)parameters[0]!;
    return choice;
});
using (var usage = System.Text.Json.JsonDocument.Parse("""{"usage":{"input_tokens":1000,"output_tokens":100}}"""))
{
    var creditModel = new Translator();
    using (var instance = new Plugin(customPlugin, commands, framework, chat, player, party, client,
        _ => throw new Exception("sent credit command"), creditModel))
    {
        command!.Handler("/tl", "--credits");
        Check(local.Last().Contains("Set your OpenAI balance"), "unset credits prompt");
        instance.Save(choice.WithCredits(new(5m)), resetCredits: true);
        var active = instance.Credits!;
        active.Record("gpt-4.1-mini", usage.RootElement);
        command.Handler("/tl", "  --CrEdIts  ");
        Check(local.Last().Contains("$4.9994") && creditModel.Count == 0, "local credit command without destination or API");
        tick!(framework);
        Check(choice.Credits == new CreditEstimate(4.99944m), "credit checkpoint");
        active.Record("gpt-4.1-mini", usage.RootElement);
        command.Handler("/tl", "disable fru");
        Check(choice.Credits == active.Current && choice.LanguageData != null, "library save preserves latest credits");
        var export = BookletFile.From(LanguageStorage.Load(choice.LanguageData, out _), "fru").Json();
        Check(!export.Contains("RemainingUsd") && !export.Contains("4.99888"), "credit estimate excluded from export");
        instance.Save(new Settings { ProtectedKey = choice.ProtectedKey, LanguageData = choice.LanguageData });
        Check(instance.Credits == active && choice.Credits == active.Current, "other settings keep active tracking");
        active.Record("gpt-4.1-mini", usage.RootElement);
    }
    choice = JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(choice))!;
    using var reopenedCredits = new Plugin(customPlugin, commands, framework, chat, player, party, client, sent.Add, creditModel);
    Check(reopenedCredits.Credits?.Current == new CreditEstimate(4.99832m) && choice.LanguageData != null,
        "flush credits on unload and restore without changing library");
    var previous = reopenedCredits.Credits!;
    reopenedCredits.Save(choice.WithCredits(new(8m)), resetCredits: true);
    previous.Record("gpt-4.1-mini", usage.RootElement);
    Check(reopenedCredits.Credits?.Current == new CreditEstimate(8m), "new balance isolated from previous requests");
    reopenedCredits.Save(new Settings { Enabled = true, ProtectedKey = [1, 2, 3] });
    Check(reopenedCredits.Credits == null && choice.Credits == null, "changing keys clears the estimate");
}
var preferenceModel = new Translator();
using (var instance = new Plugin(customPlugin, commands, framework, chat, player, party, client,
    sent.Add, preferenceModel, contextMenu: menus, readDuty: () => Encounter.TEA))
{
    int initialPrints = local.Count;
    var test = OpenMenu("LookingForGroupDetail", new SeString(new TextPayload("仕掛け 断絶")).Encode())!;
    test.OnClicked!(clicked);
    await Pump(() => local.Count > initialPrints);
    Check(preferenceModel.Last!.Glossary.Count == 0, "PF ignores player duty");
    test.OnClicked!(clicked);
    await Pump(() => local.Count > initialPrints + 1);
    Check(preferenceModel.Count == 1, "cached before Save");
    instance.Save(new Settings { Enabled = true, ProtectedKey = choice.ProtectedKey, LanguageData = preferences.Save() });
    test.OnClicked!(clicked);
    await Pump(() => local.Count > initialPrints + 2);
    Check(preferenceModel.Count == 2 && preferenceModel.Last!.Glossary.Single().Contains("static strategy"),
        "new language snapshot invalidates prior result");
    Incoming(XivChatType.Party, body: "断絶");
    await Pump(() => local.Count > initialPrints + 3);
    Check(preferenceModel.Last!.Glossary.Single().Contains("Wormhole"), "party duty passed to matcher");
}
// Registered handlers must stay local even when a normal chat destination is available.
var managementModel = new Translator();
var managementSends = new List<string>();
choice = new Settings();
using (var localOnly = new Plugin(customPlugin, commands, framework, chat, player, party, client,
    managementSends.Add, managementModel, readSelection: () => new(1, 1, -2)))
{
    int previousErrors = errors.Count;
    command!.Handler("/tl", "gLoSsArY");
    command.Handler("/tl", " DISABLE all ");
    command.Handler("/tl", " Enable  FRU, Party Finder ");
    command.Handler("/tl", "list");
    command.Handler("/tl", "search 竜詩");
    command.Handler("/tl", "SEARCH darklit");
    var snapshot = LanguageStorage.Load(choice.LanguageData, out var warning);
    Check(errors.Count == previousErrors && warning == null && snapshot.Booklets.Values.Count(b => b.Enabled) == 2 &&
        snapshot.Booklets["fru"].Enabled && snapshot.Booklets["pf"].Enabled &&
        local.Last().Contains("Darklit") && local.Last().Contains("enabled") && managementModel.Count == 0 &&
        managementSends.Count == 0, "library management, search and persistence without an API key");
    choice.Enabled = true;
    choice.ProtectedKey = [8, 9];
}
using (var active = new Plugin(customPlugin, commands, framework, chat, player, party, client,
    managementSends.Add, managementModel, readSelection: () => new(1, 1, -2), contextMenu: menus))
{
    var initial = choice.LanguageData;
    foreach (string invalid in new[] { "list extra", "search", "glossary please", "enable", "DISABLE fru, bogus",
        "enable fru,, tea", "disable,fru", "search\n", "enable all, tea" })
    {
        int previousErrors = errors.Count;
        command!.Handler("/tl", invalid);
        tick!(framework);
        Check(errors.Count == previousErrors + 1 && choice.LanguageData == initial && managementModel.Count == 0 &&
            managementSends.Count == 0, "invalid local command cannot send " + invalid);
    }
    var menu = OpenMenu("LookingForGroupDetail", new SeString(new TextPayload("竜詩")).Encode())!;
    int prints = local.Count;
    menu.OnClicked!(clicked);
    await Pump(() => local.Count > prints);
    Check(managementModel.Last!.Glossary.Single().Contains("Darklit"), "enabled booklets survive plugin restart");
    command!.Handler("/tl", "disable fru");
    prints = local.Count;
    menu.OnClicked!(clicked);
    await Pump(() => local.Count > prints);
    Check(managementModel.Count == 2 && managementModel.Last!.Glossary.Count == 0 &&
        choice.ProtectedKey!.SequenceEqual(new byte[] { 8, 9 }), "command resets previous cache and preserves key");
    command.Handler("/tl", "enable all");
    command.Handler("/tl", "disable fru, tea");
    command.Handler("/tl", "disable uwu");
    command.Handler("/tl", "enable fru, tea");
    command.Handler("/tl", "list");
    command.Handler("/tl", "search 竜詩");
    Check(!LanguageStorage.Load(choice.LanguageData, out _).Booklets["uwu"].Enabled &&
        managementModel.Count == 2 && managementSends.Count == 0, "valid commands never translated");
    command.Handler("/tl", "-- enable my microphone");
    await Pump(() => managementSends.Count == 1);
    Check(managementModel.Last!.Text == "enable my microphone" && managementSends.Single() == "/say こんにちは",
        "explicit escape takes normal outgoing path");
}
var failedEditor = new LanguageEditor(null, LanguageBook.Default, null, _ => throw new IOException());
Check(!failedEditor.Apply(addedTerm) && failedEditor.Save() == null && failedEditor.Draft == LanguageBook.Default,
    "failed storage cannot publish the candidate");
var sharedBook = BookletFile.From(LanguageBook.Default, "fru");
var merge = sharedBook.PlanMerge(LanguageBook.Default, "general");
merge.ChooseAll(false);
Check(!failedEditor.ApplyMerge(merge) && failedEditor.Draft == LanguageBook.Default && failedEditor.Save() == null,
    "failed merge save preserves active library");
var manyRules = LanguageBook.Default.WithRules(LanguageBook.Default.Rules.Concat(Enumerable.Range(0, 600)
    .Select(i => new LanguageRule(Booklet.NewId(), "Custom" + i, "Test entry"))));
LanguageBook? published = null;
var editing = new LanguageEditor(null, manyRules, null, snapshot => published = snapshot);
Check(editing.Apply(addedTerm) && editing.Saving && published == null, "large snapshot built off-thread");
editing.Sync(manyRules.Toggle(false));
async Task FinishEdit()
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    while (editing.Saving) { editing.FinishPending(); await Task.Delay(1, timeout.Token); }
}
await FinishEdit();
Check(published == null && editing.Draft.Booklets.Values.All(b => !b.Enabled), "stale rebuild cannot undo a command");
Check(editing.Apply(addedTerm), "retry large edit");
await FinishEdit();
Check(published != null && published.Rules.Contains(addedTerm) && published.Booklets.Values.All(b => !b.Enabled),
    "successful worker result publishes on the framework thread");
var mergedPlan = sharedBook.PlanMerge(editing.Draft, "general");
mergedPlan.ChooseAll(false);
Check(editing.ApplyMerge(mergedPlan) && editing.Saving, "large merge rebuild runs off-thread");
await FinishEdit();
var repeatMerge = sharedBook.PlanMerge(editing.Draft, "general");
repeatMerge.ChooseAll(false);
Check(published == editing.Draft && mergedPlan.Additions.All(r => editing.Draft.Rules.Contains(r)) &&
    !editing.ApplyMerge(repeatMerge), "publish additions once, skip empty merge");
var editedFile = sharedBook with { Entries = [sharedBook.Entries[0] with { Meaning = "My replacement" }] };
var replacePlan = editedFile.PlanMerge(LanguageBook.Default, "fru");
var reviewEditor = new LanguageEditor(null, LanguageBook.Default, null, snapshot => published = snapshot);
published = null;
Check(!reviewEditor.ApplyMerge(replacePlan) && published == null, "no publication before choosing");
replacePlan.ChooseAll(true);
Check(!failedEditor.ApplyMerge(replacePlan) && failedEditor.Draft == LanguageBook.Default, "failed replacement is atomic");
Check(reviewEditor.ApplyMerge(replacePlan) && published!.Search("My replacement", "fru").Single().Id == sharedBook.Entries[0].Id,
    "replacement-only merge published");
Console.WriteLine("Dalamud adapter tests passed with simulated services and chat submission.");

sealed class Translator : ITranslator
{
    public readonly ConcurrentQueue<(TranslationRequest Request, CancellationToken Token)> Calls = new();
    public IEnumerable<TranslationRequest> Requests => Calls.Select(c => c.Request);
    public int Count => Calls.Count;
    public TranslationRequest? Last => Requests.LastOrDefault();
    public TaskCompletionSource<string>? Gate;
    public CancellationToken Token => Calls.Last().Token;
    public Task<string> TranslateAsync(TranslationRequest request, CancellationToken ct)
    {
        var gate = Gate;
        Calls.Enqueue((request, ct));
        if (gate != null) return gate.Task;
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

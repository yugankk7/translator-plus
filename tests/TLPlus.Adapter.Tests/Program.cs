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
using Newtonsoft.Json;
using TLPlus;
using TLPlus.Core;

static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}

var options = new Settings { Enabled = true, ProtectedKey = [1, 2, 3] };
Check(JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(options))?.Translation ==
    new TranslationSettings(), "settings round-trip");
if (OperatingSystem.IsWindows())
{
    var protectedSettings = new Settings { ProtectedKey = Settings.Protect("sample-key") };
    Check(protectedSettings.ReadKey() == "sample-key" &&
        !JsonConvert.SerializeObject(protectedSettings).Contains("sample-key"), "DPAPI round-trip");
}

var local = new List<string>();
var errors = new List<string>();
var sent = new List<string>();
long partyId = 42;
ulong member = 2;
var first = Mock.Of<IPartyMember>((_, _) => 1UL);
var second = Mock.Of<IPartyMember>((_, _) => member);
var party = Mock.Of<IPartyList>((method, args) => method switch
{
    "get_Length" => 2,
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
var ui = Mock.Of<IUiBuilder>((_, _) => null);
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
IChatGui.OnHandleableChatMessageDelegate? receive = null;
var chat = Mock.Of<IChatGui>((method, args) =>
{
    switch (method)
    {
        case "add_ChatMessage": receive += (IChatGui.OnHandleableChatMessageDelegate)args[0]!; break;
        case "remove_ChatMessage": receive -= (IChatGui.OnHandleableChatMessageDelegate)args[0]!; break;
        case "Print": local.Add((string)args[0]!); break;
        case "PrintError": errors.Add((string)args[0]!); break;
        default: throw new Exception(method);
    }
    return null;
});

void Incoming(XivChatType kind, string name = "Other Player", XivChatRelationKind relation = XivChatRelationKind.PartyMember)
{
    receive!(Mock.Of<IHandleableChatMessage>((method, _) => method switch
    {
        "get_LogKind" => kind,
        "get_SourceKind" => relation,
        "get_IsHandled" => false,
        "get_Sender" => new SeString(new PlayerPayload(name, 1)),
        "get_Message" => new SeString(new TextPayload("軽減")),
        _ => throw new Exception("Unexpected chat access or mutation: " + method)
    }));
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

using (new Plugin(plugin, commands, framework, chat, player, party, client))
{
    // Load the real entry point without ever invoking the native send path.
    Check(command != null, "production plugin loads");
}
Check(removes == 1 && receive == null && tick == null, "production plugin unloads");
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
    Check(errors.Last().Contains("verify") && sent.Count == 1, "unknown party fails closed");
}
Check(receive == null && tick == null && removes == 1, "unsubscribe on unload");
collision = true;
using (new Plugin(plugin, commands, framework, chat, player, party, client, sent.Add, model))
    Check(errors.Last().Contains("already registered"), "command collision");
Check(removes == 1, "leave other plugin command alone");
Check(ChatAdapter.Command(ChatChannel.Say, "hello") == "/say hello", "fixed public destination");
Console.WriteLine("Dalamud adapter tests passed with simulated services and chat submission.");

sealed class Translator : ITranslator
{
    public int Count;
    public TranslationRequest? Last;
    public Task<string> TranslateAsync(TranslationRequest request, CancellationToken ct)
    {
        Last = request;
        Interlocked.Increment(ref Count);
        return Task.FromResult(request.Direction == Direction.Incoming ? "Mitigation" : "こんにちは");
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

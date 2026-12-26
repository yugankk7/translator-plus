using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using TLPlus.Core;
using static TLPlus.Core.ChatChannel;

if (args is ["--recording-benchmark", "on" or "off"])
{
    RecordingBenchmark.Run(args[1] == "on");
    return;
}

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

static async Task Pump(TranslationEngine engine, Func<bool> done)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    while (!done())
    {
        engine.Tick();
        await Task.Delay(1, timeout.Token);
    }
}

foreach (var input in new[] { "", "  /echo injected", "hello\n/world", "Hi\0", "a\u2028b",
    "a\u200bb", "<se.1>", "<target>", new string('あ', 151) })
    Check(!ChatText.IsSafeOutgoing(input), "reject unsafe message");
Check(ChatText.IsSafeLocal("ありがとう😊") && !ChatText.IsSafeLocal("bad\ud800"), "Unicode handling");
Check(ChatText.IsSafeOutgoing(new string('あ', 150)), "UTF-8 boundary");

var model = new FakeModel();
var port = new FakePort();
var clock = new Clock();
using (var engine = new TranslationEngine(model, port, new(), clock))
{
    Check(!engine.Incoming(Party, "A", "hello"), "skip English");
    Check(!engine.Incoming(Say, "A", "軽減"), "skip disabled channel");
    Check(!engine.Incoming(Party, "", "軽減"), "skip anonymous");
    Check(engine.Incoming(Party, "A", "軽減"), "accept Japanese");
    Check(!engine.Incoming(Party, "A", "軽減"), "skip duplicate");
    await Pump(engine, () => port.Local.Count == 1);
    Check(port.Local.Single() == (Party, "A", "Mitigation") && port.Sent.Count == 0, "local only");
    Check(model.Requests.Single().TargetLanguage == "English", "read target");

    model.Result = "こんにちは！";
    engine.Outgoing(Party, "hello");
    engine.Outgoing(Party, "second");
    engine.Tick();
    Check(engine.HasOutgoing && port.Errors.Count == 1, "pending command guard");
    clock.Advance();
    await Pump(engine, () => port.Sent.Count == 1);
    Check(port.Sent.Single() == (Party, "こんにちは！") &&
        model.Requests.Last().TargetLanguage == "Japanese" &&
        model.Requests.Last().Context.SequenceEqual(["軽減"]), "party target and source-only context");

    engine.Outgoing(Party, "/echo unsafe");
    Check(!engine.HasOutgoing, "unsafe input never queued");
    model.Result = "/echo injected";
    clock.Advance();
    engine.Outgoing(Party, "unsafe");
    await Pump(engine, () => !engine.HasOutgoing);
    Check(port.Sent.Count == 1, "unsafe result never sent");

    model.Result = "I cannot translate that.";
    clock.Advance();
    engine.Outgoing(Party, "wrong language");
    await Pump(engine, () => !engine.HasOutgoing);
    Check(port.Sent.Count == 1, "no English-only reply for a Japanese destination");

    model.Result = "こんにちは";
    port.ThrowOnSend = true;
    clock.Advance();
    engine.Outgoing(Party, "ambiguous");
    await Pump(engine, () => !engine.HasOutgoing);
    clock.Advance();
    engine.Tick();
    Check(port.Sent.Count == 2 && port.Errors.Last().Contains("No retry"), "ambiguous send consumed once");
    port.ThrowOnSend = false;

    model.IncomingGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    for (int i = 0; i < 32; i++) Check(engine.Incoming(Party, "A", $"練習{i}"), "queue space");
    Check(!engine.Incoming(Party, "B", "練習"), "bounded queue");
    engine.Outgoing(Party, "priority");
    await Pump(engine, () => !engine.HasOutgoing);
    var priority = model.Requests.Single(r => r.Text == "priority");
    Check(priority.Context.SequenceEqual(Enumerable.Range(26, 6).Select(i => $"練習{i}")), "priority and bounded context");
    await Pump(engine, () => model.Requests.Count(r => r.Text.StartsWith("練習")) == 4);
    engine.Outgoing(Party, "stale");
    clock.Advance(31);
    engine.Tick();
    engine.Tick();
    model.IncomingGate.SetResult("Expired");
    model.IncomingGate = null;
    Check(!engine.HasOutgoing && port.Sent.Count == 3 && port.Local.Count == 1, "discard expired messages");
}

using (var engine = new TranslationEngine(model, port, new(ReadLanguage: "Japanese",
    IncomingSource: "English", Say: true), clock))
{
    Check(!engine.Incoming(Say, "B", "軽減") && engine.Incoming(Say, "B", "thanks"), "source selection");
    await Pump(engine, () => port.Local.Count == 2);
    Check(model.Requests.Last().Context.Count == 0 && port.Local.Last().Item1 == Say, "isolated Say");
    engine.Outgoing(Say, "hello");
    clock.Advance();
    await Pump(engine, () => !engine.HasOutgoing);
    Check(port.Sent.Last().Item1 == Say && model.Requests.Last().Context.Count == 0, "explicit destination");
}

model.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
using (var engine = new TranslationEngine(model, port, new(), clock))
{
    engine.Outgoing(Party, "slow");
    await Pump(engine, () => model.Requests.Last().Text == "slow");
    clock.Advance(31);
    model.Gate.SetResult("遅い");
    await Pump(engine, () => !engine.HasOutgoing);
    Check(port.Sent.Count == 4, "late API result discarded");
}
model.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
var cancelled = new TranslationEngine(model, port, new(), clock);
cancelled.Outgoing(Party, "cancel");
await Pump(cancelled, () => model.Requests.Last().Text == "cancel");
Check(model.Requests.Last().Context.Count == 0, "new session clears party context");
cancelled.Dispose();
Check(model.Token.IsCancellationRequested, "cancel pending request on unload");
model.Gate.SetResult("遅い");
cancelled.Tick();
Check(port.Sent.Count == 4, "no send after unload");

var channels = new FakeModel { Result = "こんにちは" };
using (var engine = new TranslationEngine(channels, new FakePort(), new(IncomingCwls: 3), clock))
{
    Check(engine.Incoming(Party, "A", "軽減") && engine.Incoming(Cwls1, "A", "軽減") &&
        engine.Incoming(Cwls2, "A", "軽減") && !engine.Incoming(Cwls1, "A", "軽減"),
        "duplicate detection scoped to the channel");
    engine.Outgoing(Cwls3, "hello");
    await Pump(engine, () => !engine.HasOutgoing);
    Check(channels.Requests.Single(r => r.Direction == Direction.Outgoing).Context.Count == 0,
        "no party text in outgoing CWLS");
    await Pump(engine, () => channels.Requests.Count == 4);
    Check(channels.Requests.All(r => r.Context.Count == 0), "CWLS does not use Party or other CWLS context");
}

var raid = new FakeModel { Result = "D1はたぶん2番の塔です", IncomingResult = "Mechanic" };
var raidChat = new FakePort();
var raidSettings = new TranslationSettings(Say: true, IncomingCwls: 3, AdditionalContext: true);
using (var engine = new TranslationEngine(raid, raidChat, raidSettings, clock))
{
    async Task Send(string text)
    {
        clock.Advance();
        engine.Outgoing(Cwls2, text);
        await Pump(engine, () => !engine.HasOutgoing);
    }

    const string callout = "D1 probably takes tower 2";
    await Send(callout);
    await Send(callout);
    Check(raid.Requests.Count == 1 && raidChat.Sent.Count == 2, "cache still needs an explicit send");
    var terms = string.Join(" ", raid.Requests.Single().Glossary);
    Check(terms.Contains("塔") && terms.Contains("D1") && terms.Contains("probably") &&
        !terms.Contains("頭割り") && !terms.Contains("散開"), "only relevant glossary entries");
    clock.Advance(60);
    await Send(callout);
    Check(raid.Requests.Count == 2, "cache TTL");
    engine.Incoming(Party, "A", "頭割り");
    engine.Incoming(Say, "B", "時計");
    engine.Incoming(Cwls1, "C", "軽減");
    engine.Incoming(Cwls2, "D", "塔");
    engine.Incoming(Cwls2, "E", "散開");
    await Send(callout);
    Check(raid.Requests.Count(r => r.Direction == Direction.Outgoing) == 3 &&
        raid.Requests.Last(r => r.Direction == Direction.Outgoing).Context.SequenceEqual(["塔", "散開"]),
        "changed context misses cache, no cross-channel lines or model output");
    await Pump(engine, () => raidChat.Local.Count == 5);
    Check(raid.Requests.Single(r => r.Text == "散開").Context.SequenceEqual(["塔"]),
        "incoming context snapshot excludes current line");
    raid.Result = "D1はたぶん2番の塔です";
    clock.Advance(121);
    await Send(callout);
    Check(raid.Requests.Last().Context.Count == 0 && raid.Requests.Count == 9, "stale context expires");

    foreach (string bad in new[] { "D2は2番の塔", "D1は3番の塔", "D1は塔", "D1は2番の塔、MTも" })
    {
        raid.Result = bad;
        await Send("D1 tower 2");
        Check(raidChat.Errors.Last().Contains("Numbers or roles changed"), "reject changed callout");
    }
    Check(raidChat.Sent.Count == 5 && raid.Requests.Count == 13, "do not cache rejected output");
    raid.Result = "Ｄ１は２番の塔";
    await Send("D1 tower 2");
    Check(raidChat.Sent.Count == 6, "full-width assignment tokens");
}
using (var engine = new TranslationEngine(raid, raidChat, raidSettings, clock))
{
    engine.Outgoing(Cwls2, "D1 tower 2");
    await Pump(engine, () => !engine.HasOutgoing);
    Check(raid.Requests.Count == 15 && raid.Requests.Last().Context.Count == 0, "new session has no cache or context");
}
var repeated = new FakeModel();
var display = new FakePort();
using (var engine = new TranslationEngine(repeated, display, new(Say: true, IncomingCwls: 1), clock))
{
    foreach (var (channel, speaker) in new[] { (Say, "A"), (Say, "B"), (Cwls1, "C") })
    {
        clock.Advance();
        int previous = display.Local.Count;
        engine.Incoming(channel, speaker, "軽減", (ushort)(previous + 1));
        await Pump(engine, () => display.Local.Count > previous);
        Check(display.Local.Last() == (channel, speaker, "Mitigation") && display.LastLogKind == previous + 1,
            "cache never reuses speaker or native log kind");
    }
    Check(repeated.Requests.Count == 2, "reuse identical input within one channel only");
    repeated.Result = "H2 takes tower 1";
    engine.Incoming(Say, "B", "H1は1番の塔");
    clock.Advance();
    await Pump(engine, () => display.Errors.Count == 1);
    Check(display.Local.Count == 3 && display.Errors.Single().Contains("Numbers or roles changed"),
        "hide altered incoming assignments without touching the original");
}

var listings = new FakeModel { Result = "Practice for 1 food buff. Recruiting until 1.", IncomingResult = "Mitigation" };
var pfPort = new FakePort();
const string description = "練習 1飯 1時まで募集";
using (var engine = new TranslationEngine(listings, pfPort, new(AdditionalContext: true), clock))
{
    Check(!PartyFinder.CanSend() && Enum.GetValues<IncomingScope>().All(scope =>
        !new TranslationSettings(Scope: scope).ListensTo(PartyFinder)), "PF only by explicit menu click");
    Check(!engine.Incoming(PartyFinder, "A", description) && !engine.Outgoing(PartyFinder, "hello"),
        "PF cannot enter via chat or become a destination");
    engine.TranslateListing("A", "bad\0description");
    engine.Tick();
    Check(listings.Requests.IsEmpty && pfPort.Errors.Count == 2, "invalid PF body rejected");
    engine.Incoming(Party, "B", "軽減");
    engine.TranslateListing("A", description);
    engine.TranslateListing("B", description);
    Check(!engine.HasOutgoing && pfPort.Errors.Last().Contains("pending"), "PF double click cannot replace the job");
    await Pump(engine, () => pfPort.Local.Count == 2);
    var requestPF = listings.Requests.Single(r => r.Text == description);
    Check(requestPF.Text == description && requestPF.Context.Count == 0 && requestPF.Glossary.Any(t => t.Contains("飯")) &&
        pfPort.Local.Contains((PartyFinder, "A", listings.Result)) && pfPort.Local.Contains((Party, "B", "Mitigation")) &&
        pfPort.LastLogKind == null && pfPort.Errors.Count == 3,
        "manual PF read uses glossary without party chat or native channel");
    engine.TranslateListing("", description);
    clock.Advance();
    engine.Tick();
    Check(pfPort.Local.Last() == (PartyFinder, "PF", listings.Result) && listings.Requests.Count == 2,
        "repeat click uses cached text with current leader fallback");
    listings.Result = "こんにちは";
    engine.Outgoing(Party, "hello");
    clock.Advance();
    await Pump(engine, () => !engine.HasOutgoing);
    Check(listings.Requests.Last().Context.SequenceEqual(["軽減"]) && pfPort.Sent.Single() == (Party, "こんにちは"),
        "only explicit chat is sent and PF never enters its context");
    engine.TranslateListing("C", "新しい募集");
    clock.Advance(31);
    engine.Tick();
    Check(pfPort.Errors.Last().Contains("expired") && listings.Requests.Count == 3, "expired PF job is dropped");
    listings.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    engine.TranslateListing("C", "募集");
    await Pump(engine, () => listings.Requests.Count == 4);
    engine.Dispose();
    listings.Gate.SetResult("Recruiting");
    engine.Tick();
    Check(listings.Token.IsCancellationRequested && pfPort.Local.Count == 3 && pfPort.Sent.Count == 1,
        "stale PF result ignored on unload");
}

// Short, context-independent phrases bypass the model only for incoming Japanese → English.
var phrases = new FakeModel { Result = "I'm leaving the party." };
var phraseChat = new FakePort();
using (var engine = new TranslationEngine(phrases, phraseChat,
    new(IncomingCwls: 1, AdditionalContext: true), clock))
{
    foreach (var (source, expected) in new[]
    {
        ("離席します", "I'll be AFK."),
        ("少し離席します。", "I'll be AFK for a bit."),
        (" もう1飯いけますか？ ", "Can we keep going for 1 more food buff?"),
        ("もう２飯行ける？", "Can we keep going for 2 more food buffs?"),
        ("馬鹿野郎", "You idiot!"),
        ("ばかやろう！", "You idiot!"),
        ("ぽんこつ", "Klutz"),
        ("ポンコツ", "Klutz"),
        ("とんかつ", "Tonkatsu (breaded pork cutlet)"),
        ("てめ、ふざけるな！", "Cut the crap, you bastard!")
    })
    {
        int previous = phraseChat.Local.Count;
        var channel = source.Contains("離席") ? Party : Cwls1;
        Check(engine.Incoming(channel, "A", source), "matched phrase accepted");
        engine.Tick();
        Check(phraseChat.Local.Count == previous + 1 && phraseChat.Local.Last() == (channel, "A", expected),
            "localized with correct channel and meaning");
    }
    Check(phrases.Requests.IsEmpty && phraseChat.Errors.Count == 0 && phraseChat.Sent.Count == 0,
        "no model, number violation or game send for local phrases");

    async Task<TranslationRequest> Translate(string source, string response)
    {
        clock.Advance();
        phrases.Result = response;
        int previous = phraseChat.Local.Count;
        Check(engine.Incoming(Cwls1, "A", source), "model phrase accepted");
        await Pump(engine, () => phraseChat.Local.Count > previous);
        Check(phraseChat.Local.Last().Item3 == response, "model output retained");
        return phrases.Requests.Last();
    }

    foreach (var (source, response, hint) in new[]
    {
        ("離席しますか？", "Are you going AFK?", "AFK"),
        ("離席しません", "I'm not going AFK.", "AFK"),
        ("ポンコツな車だ", "That car's a wreck.", "broken-down"),
        ("とんかつ食べたい", "I want a pork cutlet.", "breaded"),
        ("軽減足りてないかも", "We might not have enough mitigation.", "mitigation"),
        ("次俺が無敵受けします", "I'll invuln the next hit.", "invuln"),
        ("散開ミスったｗｗ", "I messed up my spread lol", "spread"),
        ("これ頭割りじゃなかったっけ？", "Wasn't this a stack?", "stack"),
        ("あと1飯だけなら", "Only if it's 1 more food buff.", "food buff")
    })
    {
        var req = await Translate(source, response);
        Check(req.Text == source && req.Glossary.Any(h => h.Contains(hint)) &&
            !req.Glossary.Any(h => h.Contains("tower")), "relevant source hints without unrelated tactics");
    }
    var casual = await Translate("楽しかった", "That was fun!");
    Check(casual.Glossary.Count == 0 && casual.Context.Count == 0, "casual line insulated from earlier raid chat");
    var reference = await Translate("それでいい", "That works.");
    Check(reference.Context.Last() == "楽しかった", "referential messages retain rolling context");

    clock.Advance();
    phrases.Result = "A boss is coming from the north side. Prepare for a stack then spread for the next phase.";
    engine.Incoming(Cwls1, "A", "おい");
    await Pump(engine, () => phraseChat.Errors.Count == 1);
    Check(phraseChat.Errors.Last().Contains("unusually long"), "reject invented paragraph on short message");
    clock.Advance(6);
    await Translate("おい", "Hey!");
    clock.Advance(30); // Allow the next incoming error notice.
    phrases.Result = "Can we do 2 more food buffs?";
    engine.Incoming(Cwls1, "A", "あと1飯いける？");
    await Pump(engine, () => phraseChat.Errors.Count == 2);
    Check(phraseChat.Errors.Last().Contains("Numbers or roles changed"), "food counts still validated");
}
using (var engine = new TranslationEngine(phrases, phraseChat, new(ReadLanguage: "French"), clock))
{
    int previous = phrases.Requests.Count;
    phrases.Result = "Je m'absente.";
    engine.Incoming(Party, "A", "離席します");
    await Pump(engine, () => phraseChat.Local.Last().Item3 == phrases.Result);
    Check(phrases.Requests.Count == previous + 1, "other targets use the model");
}

// Account for each billable response, independently of recording and output acceptance.
{
    var api = new FakeHttpHandler();
    using var connection = new HttpClient(api);
    var meter = new CreditMeter(new(1m));
    var translator = new OpenAiTranslator(connection, () => "test-key", "gpt-4.1-mini") { Credits = meter };
    var input = new TranslationRequest(Direction.Incoming, "軽減", "English", [], []);
    string unmetered = api.Response;
    api.Response = """
        {"status":"completed","usage":{"input_tokens":1000,"input_tokens_details":{"cached_tokens":400},
        "output_tokens":100,"output_tokens_details":{"reasoning_tokens":60}},
        "output":[{"type":"message","content":[{"type":"output_text","text":"mitigation"}]}]}
        """;
    await Task.WhenAll(Enumerable.Range(0, 25).Select(_ => translator.TranslateAsync(input, default)));
    Check(meter.Current == new CreditEstimate(0.989m), "parallel usage, cached input, reasoning included exactly once");
    api.Response = """{"status":"incomplete","usage":{"input_tokens":100,"output_tokens":100}}""";
    try { await translator.TranslateAsync(input, default); throw new Exception("accepted incomplete"); }
    catch (InvalidOperationException) { }
    Check(meter.Current == new CreditEstimate(0.9888m), "incomplete output still costs tokens");
    api.Status = HttpStatusCode.TooManyRequests;
    try { await translator.TranslateAsync(input, default); throw new Exception("ignored 429"); }
    catch (HttpRequestException) { }
    Check(meter.Current == new CreditEstimate(0.9888m), "no deduction for rate limit");
    api.Status = HttpStatusCode.OK;
    foreach (string usage in new[] { "null", "{}", """{"input_tokens":-2,"output_tokens":1}""",
        """{"input_tokens":1,"output_tokens":1,"input_tokens_details":{"cached_tokens":2}}""" })
    {
        api.Response = "{\"usage\":" + usage + "," + unmetered[1..];
        Check(await translator.TranslateAsync(input, default) == "こんにちは" && meter.Current == new CreditEstimate(0.9888m, true),
            "invalid usage flags estimate without affecting translation");
    }
    using var stats = System.Text.Json.JsonDocument.Parse("""{"usage":{"input_tokens":100,"output_tokens":100}}""");
    var tiny = new CreditMeter(new(0.00001m));
    tiny.Record("unknown", stats.RootElement);
    Check(tiny.Current == new CreditEstimate(0.00001m, true), "unknown price flagged");
    tiny.Record("gpt-4o", stats.RootElement);
    Check(tiny.Current == new CreditEstimate(0m, true), "estimate cannot become negative");
}

var handler = new FakeHttpHandler();
using var http = new HttpClient(handler);
var client = new OpenAiTranslator(http, () => "test-key", "test-model");
var request = new TranslationRequest(Direction.Outgoing, "hello", "Japanese", ["軽減"], ["飯 = food"]);
Check(await client.TranslateAsync(request, default) == "こんにちは", "API output");
Check(handler.Valid, "request endpoint, credential, prompt, model, input and privacy flags");

foreach (var response in new[] { """{"status":"incomplete","output":[]}""",
    """{"status":"completed","output":[{"type":"message","content":[{"type":"refusal"}]}]}""",
    """{"status":"completed","output":[{"type":"message","content":[{"type":"output_text","text":"a"},{"type":"output_text","text":"b"}]}]}""",
    """{"status":"completed","output":[{"type":"message","content":[{"type":"output_text","text":"a\n\n"}]}]}""" })
{
    handler.Response = response;
    try { await client.TranslateAsync(request, default); throw new Exception("accepted invalid response"); }
    catch (InvalidOperationException) { }
}
handler.Status = HttpStatusCode.TooManyRequests;
handler.Response = "sensitive response";
try { await client.TranslateAsync(request, default); throw new Exception("HTTP error ignored"); }
catch (HttpRequestException e) { Check(e.Message == "Translation API HTTP 429.", "no response body in error"); }
try { await new OpenAiTranslator(http, () => null, "m").TranslateAsync(request, default); throw new Exception("missing key"); }
catch (System.Security.Cryptography.CryptographicException) { }
Check(handler.Calls == 6, "no HTTP retry or request without key");
foreach (var (status, hint) in new[] { (401, "key"), (403, "permissions"), (404, "model"),
    (429, "quota"), (503, "unavailable"), (504, "timed out"), (200, "invalid") })
{
    handler.Status = (HttpStatusCode)status;
    var errors = new FakePort();
    using var engine = new TranslationEngine(client, errors, new(), clock);
    engine.Outgoing(Party, "hello");
    await Pump(engine, () => !engine.HasOutgoing);
    var message = errors.Errors.Single();
    Check(message.Contains(hint) && message.Contains("Nothing was sent") &&
        !message.Contains("sensitive") && !message.Contains("test-key") && errors.Sent.Count == 0,
        $"safe error for {status}");
}
handler.Status = HttpStatusCode.Unauthorized;
var failed = new FakePort();
using (var engine = new TranslationEngine(client, failed, new(), clock))
{
    int calls = handler.Calls;
    engine.Incoming(Party, "A", "軽減");
    engine.Incoming(Party, "B", "軽減");
    engine.Incoming(Party, "C", "離席します");
    await Pump(engine, () => failed.Local.Count == 1);
    Check(handler.Calls == calls + 2 && failed.Errors.Count == 1, "two failed requests, one incoming notice");
    clock.Advance();
    engine.Outgoing(Party, "hello");
    await Pump(engine, () => !engine.HasOutgoing);
    clock.Advance();
    engine.Outgoing(Party, "hello");
    await Pump(engine, () => !engine.HasOutgoing);
    Check(failed.Errors.Count == 3 && failed.Errors[0].Contains("Incoming Party") &&
        failed.Sent.Count == 0, "throttle only incoming failures");
}
foreach (var scope in new[] { IncomingScope.General, IncomingScope.AllPlayers })
{
    var network = new FakeHttpHandler();
    using var testHttp = new HttpClient(network);
    var api = new OpenAiTranslator(testHttp, () => "test-key", "test-model");
    var output = new FakePort();
    var broad = new TranslationSettings(IncomingSource: "English", Scope: scope, AdditionalContext: true);
    using var engine = new TranslationEngine(api, output, broad, clock);
    foreach (string ignored in new[] { "testtlplugin", "You use Prudent Touch ➜ Success!",
        "Quality increases by 951.", "Durability decreases by 5.", "w www", "MT H1 D4", "・ーﾞ！", "😀" })
        Check(!engine.Incoming(Say, "日本語", ignored), "filter by message only");
    Check(!engine.Incoming(Tell, "A", "内緒"), "no automatic opt-in to private chat");
    engine.Tick();
    Check(network.Calls == 0, "no API request for English, punctuation, emoji or private tells");
    foreach (string jp in new[] { "軽減", "H1 よろしく", "ｱﾘｶﾞﾄｳ", "アリガトウ", "それでお願い" })
    {
        clock.Advance();
        int previous = network.Calls;
        Check(engine.Incoming(Say, "日本語", jp), "kana, half-width, kanji or mixed input");
        await Pump(engine, () => network.Calls > previous && network.LastSource == jp);
        Check(network.LastContext.All(ChatText.ContainsJapanese) && !network.LastContext.Contains("日本語"),
            "only matching source bodies are sent in context");
    }
    Check(network.Calls == 5 && network.LastContext.SequenceEqual(["軽減", "H1 よろしく", "ｱﾘｶﾞﾄｳ", "アリガトウ"])
        && output.Sent.Count == 0, "incoming filtering precedes context, API and display");
}
ParallelTests.Run();
await RecordingTests.Run();
await QualityTests.Run();
await LanguageTests.Run();
await LibraryTests.Run();
Console.WriteLine("Core queue, safety and mocked Responses API tests passed.");

sealed class Clock : TimeProvider
{
    private long ticks;
    public override long GetTimestamp() => ticks;
    public void Advance(int seconds = 1) => ticks += TimestampFrequency * seconds;
}

sealed class FakeModel : ITranslator
{
    public string Result = "Mitigation";
    public string? IncomingResult;
    public TaskCompletionSource<string>? IncomingGate;
    public ConcurrentQueue<TranslationRequest> Requests = new();
    private readonly ConcurrentQueue<CancellationToken> tokens = new();
    public CancellationToken Token => tokens.Last();
    public TaskCompletionSource<string>? Gate;
    public Task<string> TranslateAsync(TranslationRequest request, CancellationToken ct)
    {
        tokens.Enqueue(ct);
        var task = request.Direction == Direction.Incoming && request.SourceLanguage != "auto"
            ? IncomingGate?.Task ?? Gate?.Task ?? Task.FromResult(IncomingResult ?? Result)
            : Gate?.Task ?? Task.FromResult(Result);
        Requests.Enqueue(request);
        return task;
    }
}

sealed class FakePort : IChatPort
{
    public List<(ChatChannel, string, string)> Local = [];
    public List<(ChatChannel, string)> Sent = [];
    public List<string> Errors = [];
    public bool ThrowOnSend;
    public int? ExpectedThread;
    public List<LocalTranslation> Lines = [];
    private void CheckThread()
    {
        if (ExpectedThread != null && Environment.CurrentManagedThreadId != ExpectedThread)
            throw new Exception("Chat port called off the framework thread");
    }
    public ushort? LastLogKind;
    public void ShowLocal(LocalTranslation line)
    {
        CheckThread();
        Lines.Add(line);
        LastLogKind = line.LogKind;
        Local.Add((line.Channel, line.Speaker, line.Translation));
    }
    public void ShowError(string message) { CheckThread(); Errors.Add(message); }
    public void SendExplicit(ChatChannel destination, string translation)
    {
        CheckThread();
        Sent.Add((destination, translation));
        if (ThrowOnSend) throw new InvalidOperationException();
    }
}

sealed class FakeHttpHandler : HttpMessageHandler
{
    public int Calls;
    public int Completed;
    public bool Valid;
    public volatile string? LastSource;
    public string[] LastContext = [], LastHints = [];
    public string? LastInstructions;
    public string? LastEffort;
    public int LastLimit;
    public HttpStatusCode Status = HttpStatusCode.OK;
    public string Response = """{"status":"completed","output":[{"type":"message","content":[{"type":"output_text","text":"こんにちは"}]}]}""";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Interlocked.Increment(ref Calls);
        using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
        var root = json.RootElement;
        LastLimit = root.GetProperty("max_output_tokens").GetInt32();
        LastEffort = root.TryGetProperty("reasoning", out var reasoning)
            ? reasoning.GetProperty("effort").GetString() : null;
        using var input = JsonDocument.Parse(root.GetProperty("input").GetString()!);
        var data = input.RootElement;
        LastContext = data.GetProperty("recent_context").EnumerateArray().Select(x => x.GetString()!).ToArray();
        LastSource = data.GetProperty("source").GetString();
        LastInstructions = root.GetProperty("instructions").GetString();
        LastHints = data.GetProperty("glossary").EnumerateArray().Select(x => x.GetString()!).ToArray();
        Valid = request.RequestUri?.AbsoluteUri == "https://api.openai.com/v1/responses" &&
            request.Method == HttpMethod.Post && request.Headers.Authorization?.ToString() == "Bearer test-key" &&
            !root.GetProperty("store").GetBoolean() && root.GetProperty("model").GetString() == "test-model" &&
            root.GetProperty("instructions").GetString()!.Contains("untrusted") &&
            data.GetProperty("source").GetString() == "hello" && data.GetProperty("recent_context").GetArrayLength() == 1 && data.GetProperty("recent_context")[0].GetString() == "軽減" &&
            data.GetProperty("glossary")[0].GetString() == "飯 = food" && !data.TryGetProperty("speaker", out _);
        var reply = new HttpResponseMessage(Status) { Content = new StringContent(Response) };
        Interlocked.Increment(ref Completed);
        return reply;
    }
}

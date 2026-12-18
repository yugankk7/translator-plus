using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using TLPlus.Core;
using static TLPlus.Core.ChatChannel;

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
    engine.Outgoing("hello");
    engine.Outgoing("second");
    engine.Tick();
    Check(model.Requests.Count == 1 && port.Errors.Count == 1, "rate limit and pending command guard");
    clock.Advance();
    await Pump(engine, () => port.Sent.Count == 1);
    Check(port.Sent.Single() == (Party, "こんにちは！") &&
        model.Requests.Last().TargetLanguage == "Japanese" &&
        model.Requests.Last().Context.SequenceEqual(["軽減"]), "party target and source-only context");

    engine.Outgoing("/echo unsafe");
    Check(!engine.HasOutgoing, "unsafe input never queued");
    model.Result = "/echo injected";
    clock.Advance();
    engine.Outgoing("hello");
    await Pump(engine, () => !engine.HasOutgoing);
    Check(port.Sent.Count == 1, "unsafe result never sent");

    model.Result = "I cannot translate that.";
    clock.Advance();
    engine.Outgoing("hello");
    await Pump(engine, () => !engine.HasOutgoing);
    Check(port.Sent.Count == 1, "no English-only reply for a Japanese destination");

    model.Result = "こんにちは";
    port.ThrowOnSend = true;
    clock.Advance();
    engine.Outgoing("hello");
    await Pump(engine, () => !engine.HasOutgoing);
    clock.Advance();
    engine.Tick();
    Check(port.Sent.Count == 2 && port.Errors.Last().Contains("No retry"), "ambiguous send consumed once");
    port.ThrowOnSend = false;

    for (int i = 0; i < 8; i++) Check(engine.Incoming(Party, "A", $"練習{i}"), "queue space");
    Check(!engine.Incoming(Party, "B", "練習"), "bounded queue");
    engine.Outgoing("priority");
    await Pump(engine, () => !engine.HasOutgoing);
    Check(model.Requests.Last().Text == "priority" && model.Requests.Last().Context.Count == 6, "priority and bounded context");
    engine.Outgoing("stale");
    clock.Advance(31);
    engine.Tick();
    engine.Tick();
    Check(!engine.HasOutgoing && port.Sent.Count == 3 && port.Local.Count == 1, "discard expired messages");
}

using (var engine = new TranslationEngine(model, port, new(ReadLanguage: "Japanese",
    IncomingSource: "English", Say: true, Destination: Say), clock))
{
    Check(!engine.Incoming(Say, "B", "軽減") && engine.Incoming(Say, "B", "thanks"), "source selection");
    await Pump(engine, () => port.Local.Count == 2);
    Check(model.Requests.Last().Context.Count == 0 && port.Local.Last().Item1 == Say, "isolated Say");
    engine.Outgoing("hello");
    clock.Advance();
    await Pump(engine, () => !engine.HasOutgoing);
    Check(port.Sent.Last().Item1 == Say && model.Requests.Last().Context.Count == 0, "explicit destination");
}

model.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
using (var engine = new TranslationEngine(model, port, new(), clock))
{
    engine.Outgoing("slow");
    await Pump(engine, () => model.Requests.Last().Text == "slow");
    clock.Advance(31);
    model.Gate.SetResult("遅い");
    await Pump(engine, () => !engine.HasOutgoing);
    Check(port.Sent.Count == 4, "late API result discarded");
}
model.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
var cancelled = new TranslationEngine(model, port, new(), clock);
cancelled.Outgoing("cancel");
await Pump(cancelled, () => model.Requests.Last().Text == "cancel");
Check(model.Requests.Last().Context.Count == 0, "new session clears party context");
cancelled.Dispose();
Check(model.Token.IsCancellationRequested, "cancel pending request on unload");
model.Gate.SetResult("遅い");
cancelled.Tick();
Check(port.Sent.Count == 4, "no send after unload");

var channels = new FakeModel { Result = "こんにちは" };
using (var engine = new TranslationEngine(channels, new FakePort(), new(Destination: Cwls3, IncomingCwls: 3), clock))
{
    Check(engine.Incoming(Party, "A", "軽減") && engine.Incoming(Cwls1, "A", "軽減") &&
        engine.Incoming(Cwls2, "A", "軽減") && !engine.Incoming(Cwls1, "A", "軽減"),
        "duplicate detection scoped to the channel");
    engine.Outgoing("hello");
    await Pump(engine, () => !engine.HasOutgoing);
    Check(channels.Requests.Single().Context.Count == 0, "no party text in outgoing CWLS");
    for (int i = 2; i <= 4; i++)
    {
        clock.Advance();
        await Pump(engine, () => channels.Requests.Count == i);
    }
    Check(channels.Requests.All(r => r.Context.Count == 0), "CWLS does not use Party or other CWLS context");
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
    """{"status":"completed","output":[{"type":"message","content":[{"type":"output_text","text":"a\n"}]}]}""" })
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
    engine.Outgoing("hello");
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
    engine.Incoming(Party, "A", "軽減");
    engine.Incoming(Party, "B", "軽減");
    await Pump(engine, () => failed.Errors.Count == 1);
    clock.Advance();
    engine.Outgoing("hello");
    await Pump(engine, () => !engine.HasOutgoing);
    clock.Advance();
    int calls = handler.Calls;
    await Pump(engine, () => handler.Calls > calls);
    clock.Advance();
    engine.Outgoing("hello");
    await Pump(engine, () => !engine.HasOutgoing);
    Check(failed.Errors.Count == 3 && failed.Errors[0].Contains("Incoming Party") &&
        failed.Sent.Count == 0, "throttle only incoming failures");
}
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
    public ConcurrentQueue<TranslationRequest> Requests = new();
    public CancellationToken Token;
    public TaskCompletionSource<string>? Gate;
    public Task<string> TranslateAsync(TranslationRequest request, CancellationToken ct)
    {
        Token = ct;
        Requests.Enqueue(request);
        return Gate?.Task ?? Task.FromResult(Result);
    }
}

sealed class FakePort : IChatPort
{
    public List<(ChatChannel, string, string)> Local = [];
    public List<(ChatChannel, string)> Sent = [];
    public List<string> Errors = [];
    public bool ThrowOnSend;
    public void ShowLocal(ChatChannel channel, string speaker, string translation) => Local.Add((channel, speaker, translation));
    public void ShowError(string message) => Errors.Add(message);
    public void SendExplicit(ChatChannel destination, string translation)
    {
        Sent.Add((destination, translation));
        if (ThrowOnSend) throw new InvalidOperationException();
    }
}

sealed class FakeHttpHandler : HttpMessageHandler
{
    public int Calls;
    public bool Valid;
    public HttpStatusCode Status = HttpStatusCode.OK;
    public string Response = """{"status":"completed","output":[{"type":"message","content":[{"type":"output_text","text":"こんにちは"}]}]}""";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Calls++;
        using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
        var root = json.RootElement;
        using var input = JsonDocument.Parse(root.GetProperty("input").GetString()!);
        var data = input.RootElement;
        Valid = request.RequestUri?.AbsoluteUri == "https://api.openai.com/v1/responses" &&
            request.Method == HttpMethod.Post && request.Headers.Authorization?.ToString() == "Bearer test-key" &&
            !root.GetProperty("store").GetBoolean() && root.GetProperty("model").GetString() == "test-model" &&
            root.GetProperty("instructions").GetString()!.Contains("untrusted") &&
            data.GetProperty("source").GetString() == "hello" && data.GetProperty("recent_context").GetArrayLength() == 1 && data.GetProperty("recent_context")[0].GetString() == "軽減" &&
            data.GetProperty("glossary")[0].GetString() == "飯 = food" && !data.TryGetProperty("speaker", out _);
        return new(Status) { Content = new StringContent(Response) };
    }
}

using TLPlus.Core;
using System.Net;
using System.Text.Json;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
var model = new FakeModel();
var port = new FakePort();
var engine = new TranslationEngine(model, port, new());
Check(!await engine.IncomingAsync("name", "hello", true, false, [], default), "skip English");
Check(!await engine.IncomingAsync("name", "軽減", true, true, [], default), "skip echo");
Check(!await engine.IncomingAsync("name", "軽減", false, false, [], default), "skip private channel");
Check(await engine.IncomingAsync("name", "軽減", true, false, [], default), "translate JP");
Check(port.Local == 1 && port.Sent == 0, "incoming local only");
model.Result = "こんにちは！";
await engine.OutgoingAsync("hello", "party-session-1", [], default);
Check(port.Sent == 1 && model.Last?.TargetLanguage == "Japanese", "outgoing translation");
model.Result = "/echo injected";
try { await engine.OutgoingAsync("hello", "party-session-1", [], default); throw new Exception("unsafe send"); }
catch (InvalidOperationException) { }
Check(port.Sent == 1, "no slash command");
Check(!ChatText.IsSafeOutgoing("hello\n/world"), "no newline");
Check(!ChatText.IsSafeOutgoing(new string('あ', 151)), "byte limit");
using var http = new HttpClient(new FakeHttpHandler());
var client = new OpenAiTranslator(http, () => "test-key", "test-model");
Check(await client.TranslateAsync(new(Direction.Outgoing, "hello", "Japanese", [], []), default) == "こんにちは", "API output");
Console.WriteLine("Core smoke tests passed.");

sealed class FakeModel : ITranslator
{
    public string Result = "Mitigation";
    public TranslationRequest? Last;
    public Task<string> TranslateAsync(TranslationRequest request, CancellationToken ct)
    { Last = request; return Task.FromResult(Result); }
}
sealed class FakePort : IChatPort
{
    public int Local, Sent;
    public Task ShowLocalAsync(string speaker, string translation, CancellationToken ct)
    { Local++; return Task.CompletedTask; }
    public Task SendExplicitAsync(string capturedDestination, string translation, CancellationToken ct)
    { Sent++; return Task.CompletedTask; }
}
sealed class FakeHttpHandler : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
        if (json.RootElement.GetProperty("store").GetBoolean() ||
            request.Headers.Authorization?.Parameter != "test-key" ||
            request.RequestUri?.AbsolutePath != "/v1/responses") throw new Exception("bad request");
        return new(HttpStatusCode.OK)
        { Content = new StringContent("""{"status":"completed","output":[{"type":"message","content":[{"type":"output_text","text":"こんにちは"}]}]}""") };
    }
}

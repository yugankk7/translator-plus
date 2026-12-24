using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using TLPlus.Core;
using static TLPlus.Core.ChatChannel;

internal static class RecordingTests
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static async Task Until(Func<bool> done, TranslationEngine? engine = null)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!done())
        {
            engine?.Tick();
            await Task.Delay(1, timeout.Token);
        }
    }

    private static RecordingWriter Writer(string folder, RecordingOptions? options = null) =>
        new(new RecordingStore(folder), "1.3.2", options ?? new(), TimeProvider.System);

    private static string[] Files(string folder) =>
        Directory.Exists(folder) ? Directory.GetFiles(folder, "*.jsonl.gz", SearchOption.AllDirectories) : [];

    private static JsonElement[] Read(string file)
    {
        using var gzip = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, new UTF8Encoding(false, true));
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => JsonSerializer.Deserialize<JsonElement>(s)).ToArray();
    }

    private static void Local(TranslationEngine engine, int count = 1)
    {
        for (int i = 0; i < count; i++)
        {
            engine.Incoming(Party, Guid.NewGuid().ToString(), "離席");
            engine.Tick();
        }
    }

    public static async Task Run()
    {
        var root = Directory.CreateTempSubdirectory("TLPlusTests-");
        try
        {
            await Buffering(Path.Combine(root.FullName, "buffer"));
            await Storage(Path.Combine(root.FullName, "rotation"));
            await Errors();
            await Lifecycle(Path.Combine(root.FullName, "life"));
            await Correlation(Path.Combine(root.FullName, "parallel"));
            await Api(Path.Combine(root.FullName, "api"));
        }
        finally { root.Delete(true); }
        Console.WriteLine("Recording, privacy, storage failure and parallel correlation tests passed.");
    }

    private static async Task Buffering(string path)
    {
        var port = new FakePort();
        using var engine = new TranslationEngine(new FakeModel(), port, new(), new Clock());
        Local(engine);
        Check(!Directory.Exists(path), "disabled");
        using var writer = Writer(path);
        engine.SetRecorder(writer);
        writer.Flush();
        await Task.Delay(25);
        Check(!Directory.Exists(path), "empty flush never touches folder");
        Local(engine, 3);
        await Until(() => writer.Buffered is > 0 and < 4500);
        Check(!Directory.Exists(path), "RAM only");
        writer.Flush();
        await Until(() => writer.Saved == 3);
        var records = Read(Files(path).Single());
        Check(records.Length == 4 && records[0].GetProperty("prompts").GetProperty("p1")
            .GetProperty("instructions").GetString() == OpenAiTranslator.Instructions, "single header");
        Check(records.Skip(1).All(x => x.GetProperty("original").GetString() == "離席" &&
            x.GetProperty("final").GetProperty("source").GetString() == "local_dictionary" &&
            !x.TryGetProperty("request", out _)), "local roundtrip");
        Local(engine);
        engine.SetRecorder(null);
        writer.Dispose();
        await writer.Completion;
        Local(engine, 10);
        Check(writer.Saved == 4 && writer.Buffered == 0 && Files(path).Length == 2, "disable drains once");
        using var size = Writer(path, new() { Threshold = 1 });
        engine.SetRecorder(size);
        Local(engine);
        await Until(() => size.Saved == 1);
        size.Dispose();
        await size.Completion;
        using var timer = Writer(path, new() { Interval = TimeSpan.FromMilliseconds(50) });
        engine.SetRecorder(timer);
        Local(engine);
        await Until(() => timer.Saved == 1);
        await Task.Delay(150);
        Check(Files(path).Length == 4 && timer.Dropped == 0, "one timed flush, no idle files");
        timer.Dispose();
        await timer.Completion;
    }

    private static async Task Storage(string folder)
    {
        var options = new RecordingOptions { FileLimit = 1800 };
        using var writer = Writer(folder, options);
        using var engine = new TranslationEngine(new FakeModel(), new FakePort(), new(), new Clock());
        engine.SetRecorder(writer);
        Local(engine, 64);
        writer.Dispose();
        await writer.Completion;
        string[] originals = Files(folder);
        Check(originals.Length > 1 && originals.All(f => new FileInfo(f).Length <= options.FileLimit) &&
            originals.Sum(f => Read(f).Length - 1) == 64, "rotation includes independent headers");
        var first = originals.First();
        string temp = first + ".tmp";
        File.WriteAllText(temp, "incomplete");
        string unrelated = Path.Combine(Path.GetDirectoryName(first)!, "keep.jsonl.gz");
        File.WriteAllText(unrelated, "not owned");
        File.SetLastWriteTimeUtc(temp, DateTime.UtcNow.AddDays(-1));
        File.SetLastWriteTimeUtc(first, DateTime.UtcNow.AddDays(-31));
        var corrupt = originals[1];
        File.WriteAllText(corrupt, "bad gzip");
        using var next = Writer(folder);
        engine.SetRecorder(next);
        Local(engine);
        next.Dispose();
        await next.Completion;
        Check(!File.Exists(temp) && !File.Exists(first) && File.Exists(unrelated) &&
            Read(Files(folder).Except(originals).Single(f => f != unrelated)).Length == 2 &&
            originals.Skip(2).All(f => Read(f).Length > 1), "age cleanup and isolated corruption");
        using var quota = Writer(folder, new() { StorageLimit = 2000 });
        engine.SetRecorder(quota);
        Local(engine);
        quota.Dispose();
        await quota.Completion;
        Check(quota.Saved == 1 && Files(folder).Sum(f => new FileInfo(f).Length) <= 2050 &&
            File.Exists(unrelated), "quota deletes oldest owned data only");
    }

    private sealed class FaultStore(Exception error) : IRecordingStore
    {
        public readonly ManualResetEventSlim Release = new();
        public volatile bool Entered;
        public long Save(byte[] header, List<byte[]> rows, DateTimeOffset now, RecordingOptions options)
        {
            Entered = true;
            Release.Wait(TimeSpan.FromSeconds(10));
            throw error;
        }
    }

    private static async Task Errors()
    {
        foreach (Exception error in new Exception[] { new IOException("full"), new UnauthorizedAccessException() })
        {
            var store = new FaultStore(error);
            var options = new RecordingOptions { Threshold = 1, MemoryLimit = 18000 };
            using var writer = new RecordingWriter(store, "test", options, TimeProvider.System);
            var port = new FakePort();
            using var engine = new TranslationEngine(new FakeModel(), port, new(), new Clock());
            engine.SetRecorder(writer);
            Local(engine);
            await Until(() => store.Entered);
            Local(engine, 200);
            Check(port.Local.Count == 201 && writer.Dropped > 0 && writer.Buffered <= options.MemoryLimit,
                "stalled storage cannot block delivery or grow the recording buffer");
            engine.Dispose();
            writer.Dispose();
            Check(!writer.Completion.IsCompleted, "non-blocking disposal");
            store.Release.Set();
            await writer.Completion;
            Check(writer.Saved == 0 && writer.Dropped == 201 && writer.Buffered == 0, "bounded storage failure");
        }
    }

    private static async Task Lifecycle(string folder)
    {
        var clock = new Clock();
        var port = new FakePort();
        var model = new FakeModel();
        using var engine = new TranslationEngine(model, port, new(), clock);
        using var first = Writer(folder);
        using var second = Writer(folder);
        engine.SetRecorder(first);
        engine.Incoming(Party, "S", "軽減");
        await Until(() => port.Local.Count == 1, engine);
        model.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.Outgoing(Party, "pending");
        await Until(() => model.Requests.Count == 2, engine);
        engine.SetRecorder(null);
        first.Dispose();
        await first.Completion;
        engine.SetRecorder(second);
        model.Gate.SetResult("遅い");
        await Until(() => !engine.HasOutgoing, engine);
        Check(port.Sent.Count == 1, "switching recorder does not cancel /tl");
        model.Gate = null;
        engine.Incoming(Party, "B", "次はお願い");
        await Until(() => port.Local.Count == 2, engine);
        Check(model.Requests.Last().Context.Single() == "軽減", "unchanged live context");
        model.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        for (int i = 0; i < 32; i++) engine.Incoming(Party, "S", $"練習{i}");
        engine.Incoming(Party, "S", "溢れ");
        engine.Tick();
        clock.Advance(31);
        engine.Tick();
        engine.Outgoing(Party, "cancel me");
        engine.CancelOutgoing();
        engine.Incoming(Party, "S", "残り");
        engine.Dispose();
        second.Dispose();
        await second.Completion;
        model.Gate.SetResult("stale");
        var rows = Files(folder).SelectMany(f => Read(f).Skip(1)).ToArray();
        Check(rows.Select(r => r.GetProperty("session_id").GetGuid()).Distinct().Count() == 2 &&
            rows.Count(r => Outcome(r) == "recording_stopped") == 1 &&
            rows.Count(r => Outcome(r) == "cancelled") == 2 && rows.Count(r => Outcome(r) == "expired") == 32 &&
            rows.Count(r => Outcome(r) == "skipped") == 1, "stop, re-enable, overflow, expiry and cancellation");
        Check(rows.All(r => !r.ToString().Contains("stale")) && port.Local.Count == 2, "late results discarded");
    }

    private static string? Outcome(JsonElement row) => row.GetProperty("final").GetProperty("outcome").GetString();

    private sealed class ParallelHandler : HttpMessageHandler
    {
        public readonly TaskCompletionSource<bool>[] Gates = Enumerable.Range(0, 4)
            .Select(_ => new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        public int Active;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            using var input = JsonDocument.Parse(json.RootElement.GetProperty("input").GetString()!);
            int index = input.RootElement.GetProperty("source").GetString()![^1] - '0';
            Interlocked.Increment(ref Active);
            await Gates[index].Task;
            Interlocked.Decrement(ref Active);
            return new(HttpStatusCode.OK) { Content = new StringContent(Success($"Practice {index}")) };
        }
    }

    private static async Task Correlation(string folder)
    {
        var handler = new ParallelHandler();
        using var http = new HttpClient(handler);
        var clock = new Clock();
        var port = new FakePort();
        using var writer = Writer(folder);
        using var engine = new TranslationEngine(new OpenAiTranslator(http, () => "secret", "test-model"),
            port, new(), clock);
        engine.SetRecorder(writer);
        for (int i = 0; i < 4; i++) engine.Incoming(Party, "S", $"練習{i}");
        await Until(() => handler.Active == 4, engine);
        for (int i = 3; i >= 0; i--)
        {
            Check(port.Local.Count == 0, "no overtaking");
            handler.Gates[i].SetResult(true);
            await Until(() => handler.Active == i, engine);
            clock.Advance();
        }
        await Until(() => port.Local.Count == 4, engine);
        writer.Dispose();
        await writer.Completion;
        var rows = Read(Files(folder).Single()).Skip(1).ToArray();
        Check(rows.Length == 4 && rows.Select(r => r.GetProperty("id").GetGuid()).Distinct().Count() == 4, "unique IDs");
        for (int i = 0; i < 4; i++)
        {
            var r = rows[i];
            Check(r.GetProperty("sequence").GetInt32() == i + 1 && r.GetProperty("original").GetString() == $"練習{i}" &&
                r.GetProperty("attempts")[0].GetProperty("response").GetProperty("output")[0]
                    .GetProperty("content")[0].GetProperty("text").GetString() == $"Practice {i}" &&
                port.Local[i].Item3 == $"Practice {i}", "out-of-order attempt correlation");
        }
    }

    private static string Success(string text) => JsonSerializer.Serialize(new
    {
        status = "completed", model = "test-model", id = "sensitive-response-id", metadata = new { token = "secret" },
        output = new[] { new { type = "message", status = "completed",
            content = new[] { new { type = "output_text", text } } } },
        usage = new { input_tokens = 436, output_tokens = 18, input_tokens_details = new { cached_tokens = 12 },
            output_tokens_details = new { reasoning_tokens = 4 } }
    });

    private static async Task Api(string folder)
    {
        var handler = new FakeHttpHandler();
        using var http = new HttpClient(handler);
        var port = new FakePort();
        var clock = new Clock();
        using var writer = Writer(folder);
        using var engine = new TranslationEngine(new OpenAiTranslator(http, () => "sk-secret", "test-model"), port,
            new(Scope: IncomingScope.AllPlayers, IncludeTells: true), clock);
        handler.Response = Success("Before");
        engine.Incoming(Party, "Player Name", "記録前");
        await Until(() => port.Local.Count == 1, engine);
        engine.SetRecorder(writer);
        handler.Response = Success("private response");
        engine.Incoming(Tell, "Player Name", "内緒");
        await Until(() => port.Local.Count == 2, engine);
        handler.Response = Success("よろしくお願いします");
        engine.Incoming(Party, "Player Name", "よろしくお願いします\uE034");
        await Until(() => port.Local.Count == 3, engine);
        engine.Incoming(Party, "Player Name", "よろしくお願いします\uE034");
        handler.Response = Success("Thanks for joining for one food buff!");
        engine.Incoming(Party, "Player Name", "1飯ご一緒ありがとうございましたっ♪");
        await Until(() => port.Errors.Count == 1, engine);
        handler.Response = """
            {"status":"incomplete","incomplete_details":{"reason":"max_output_tokens"},
             "output":[{"type":"message","status":"incomplete","content":[{"type":"output_text","text":"Recruiting..."}]}]}
            """;
        clock.Advance(31);
        engine.Incoming(Shout, "Player Name", "練習募集 https://example.org/private");
        await Until(() => port.Errors.Count == 2, engine);
        Check(port.Errors.Last().Contains("500-token limit") && !port.Errors.Last().Contains("Recruiting"),
            "fixed, safe output limit notice");
        handler.Response = Success("Welcome");
        engine.TranslateListing("Player Name", "募集です");
        await Until(() => port.Local.Count == 4, engine);
        engine.TranslateListing("Player Name", "募集です");
        await Until(() => port.Local.Count == 5, engine);
        handler.Response = Success("お願いします");
        engine.Outgoing(Party, "Please");
        await Until(() => !engine.HasOutgoing, engine);
        handler.Status = HttpStatusCode.TooManyRequests;
        handler.Response = """{"error":{"code":"rate_limit_exceeded","message":"sk-secret sensitive-response-id"}}""";
        int calls = handler.Completed;
        engine.Incoming(Shout, "Player Name", "再試行");
        await Until(() => handler.Completed > calls, engine);
        handler.Status = HttpStatusCode.OK;
        handler.Response = Success("Retry");
        await Until(() => { clock.Advance(); return port.Local.Count == 6; }, engine);
        handler.Response = Success("sk-secret user@example.org Bearer OtherSecret");
        engine.Incoming(Shout, "Player Name", "秘密 sk-secret");
        await Until(() => port.Local.Count == 7, engine);
        handler.Response = "invalid sk-secret";
        engine.TranslateListing("Player Name", "無効");
        await Until(() => port.Errors.Count == 3, engine);
        handler.Response = """{"status":"completed","output":[{"type":"message","content":[{"type":"refusal","refusal":"Cannot comply"}]}]}""";
        engine.TranslateListing("Player Name", "拒否");
        await Until(() => port.Errors.Count == 4, engine);
        handler.Response = Success("  一緒に行きましょう  ");
        engine.Outgoing(Party, "Let's go", "   Let's go");
        await Until(() => !engine.HasOutgoing, engine);
        Local(engine);
        writer.Dispose();
        await writer.Completion;
        var file = Files(folder).Single();
        var rows = Read(file).Skip(1).ToArray();
        var all = string.Join("\n", rows.Select(r => r.ToString()));
        foreach (var privacy in new[] { "sk-secret", "OtherSecret", "sensitive-response-id", "example.org",
            "Player Name", "記録前", "内緒", "private response", "Authorization", "metadata" })
            Check(!all.Contains(privacy), "sensitive field excluded: " + privacy);
        JsonElement Row(string original) => rows.Single(r => r.GetProperty("original").GetString() == original);
        var first = rows[0];
        Check(first.GetProperty("original").GetString() == "よろしくお願いします\uE034" &&
            first.GetProperty("request").GetProperty("input").GetProperty("omitted_context_count").GetInt32() == 0 &&
            first.GetProperty("attempts")[0].GetProperty("response").GetProperty("usage").GetProperty("cached_tokens").GetInt32() == 12 &&
            Outcome(first) == "displayed" && Outcome(rows[1]) == "skipped", "untranslated evidence and duplicate");
        var reject = rows[2];
        Check(reject.GetProperty("request").GetProperty("input").GetProperty("omitted_context_count").GetInt32() == 1, "pre-consent history excluded on contextual line");
        Check(Outcome(reject) == "rejected" &&
            reject.GetProperty("validation").GetProperty("source_tokens")[0].GetString() == "1" &&
            reject.GetProperty("validation").GetProperty("candidate_tokens").GetArrayLength() == 0 &&
            reject.GetProperty("attempts")[0].ToString().Contains("one food buff"), "validation evidence");
        Check(rows[3].GetProperty("attempts")[0].GetProperty("response").GetProperty("incomplete_reason")
            .GetString() == "max_output_tokens" && Outcome(rows[3]) == "failed", "incomplete response");
        var attempts = Row("再試行").GetProperty("attempts");
        Check(attempts.GetArrayLength() == 2 && attempts[0].GetProperty("http_status").GetInt32() == 429 &&
            attempts[1].GetProperty("http_status").GetInt32() == 200 && Outcome(Row("Please")) == "submitted" &&
            rows[5].GetProperty("final").GetProperty("source").GetString() == "session_cache" &&
            Row("無効").GetProperty("attempts")[0].GetProperty("parser_result").GetString() == "invalid_json",
            "retry, cache, submission and invalid JSON");
        var trimmed = Row("   Let's go");
        Check(trimmed.GetProperty("request").GetProperty("input").GetProperty("source").GetString() == "Let's go" &&
            trimmed.GetProperty("candidate").GetString() == "一緒に行きましょう" &&
            trimmed.GetProperty("attempts")[0].ToString().Contains("  一緒に行きましょう  ") &&
            Row("拒否").GetProperty("attempts")[0].ToString().Contains("Cannot comply"),
            "distinct pre-trim source, model output, submitted text and refusal evidence");
        if (Environment.GetEnvironmentVariable("TLPLUS_SYNTHETIC_SAMPLE") is string destination)
            File.Copy(file, destination);
    }
}

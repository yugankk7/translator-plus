using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using TLPlus.Core;
using static TLPlus.Core.ChatChannel;

internal static class ParallelTests
{
    public static void Run()
    {
        Burst();
        CacheAndLocal();
        Failures();
        PriorityAndDisposal();
        RateLimits();
        Console.WriteLine("Parallel dispatch, ordering, cancellation and rate limit tests passed.");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    // Pump synchronously to exercise the framework thread contract. No real
    // time passes on the engine clock unless the test explicitly advances it.
    private static void Pump(TranslationEngine engine, Func<bool> done)
    {
        var timer = Stopwatch.StartNew();
        while (!done())
        {
            engine.Tick();
            if (timer.Elapsed.TotalSeconds > 5) throw new TimeoutException("Expected translation event");
            Thread.Sleep(1);
        }
    }

    private sealed record Call(TranslationRequest Request, CancellationToken Token)
    {
        public readonly TaskCompletionSource<string> Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Controlled : ITranslator
    {
        public readonly ConcurrentQueue<Call> Calls = new();
        public int Active;
        public int Peak;
        public Call this[string text] => Calls.Single(c => c.Request.Text == text);

        public async Task<string> TranslateAsync(TranslationRequest request, CancellationToken ct)
        {
            var call = new Call(request, ct);
            int count = Interlocked.Increment(ref Active);
            lock (Calls) Peak = Math.Max(count, Peak);
            Calls.Enqueue(call);
            // Deliberately ignore cancellation. The engine must discard late success.
            try { return await call.Reply.Task.ConfigureAwait(false); }
            finally { Interlocked.Decrement(ref Active); }
        }
    }

    private static void Burst()
    {
        var model = new Controlled();
        var port = new FakePort { ExpectedThread = Environment.CurrentManagedThreadId };
        using var engine = new TranslationEngine(model, port, new(), new Clock());
        for (int i = 0; i < 32; i++)
            Check(engine.Incoming(Party, $"P{i}", $"練習{i}", (ushort)i), "32 queued lines accepted");
        Check(!engine.Incoming(Party, "P", "満員"), "reject overflow without displacing an earlier line");
        engine.Tick();
        Pump(engine, () => model.Calls.Count >= 4);
        Check(model.Active == 4 && model.Calls.All(c => int.Parse(c.Request.Text[2..]) < 4),
            "first four requests overlap with no clock advance");
        for (int i = 32; i < 36; i++)
            Check(engine.Incoming(Party, $"P{i}", $"練習{i}", (ushort)i), "32 waiting plus four active");
        Check(!engine.Incoming(Party, "P", "満員"), "bounded under load");

        // Hold the oldest three and repeatedly refill the fourth slot. A
        // scheduler that waits for an entire group of four would stall here.
        for (int i = 3; i < 36; i++)
        {
            Pump(engine, () => model.Calls.Count >= i + 1);
            Check(model.Calls.Count == i + 1 && port.Local.Count == 0, "one refill, no overtaking");
            var call = model[$"練習{i}"];
            Check(call.Request.Context.SequenceEqual(Enumerable.Range(Math.Max(0, i - 6), Math.Min(i, 6))
                .Select(n => $"練習{n}")), "context frozen at acceptance");
            call.Reply.SetResult($"Practice {i}");
        }
        for (int i = 2; i >= 0; i--) model[$"練習{i}"].Reply.SetResult($"Practice {i}");
        Pump(engine, () => port.Local.Count == 36);
        Check(model.Peak == 4 && model.Calls.Count == 36 && port.Errors.Count == 0 &&
            port.Lines.Select((line, i) => line == new LocalTranslation(Party, $"P{i}", $"練習{i}",
                $"Practice {i}", (ushort)i)).All(x => x), "every result displayed once in original order");
    }

    private static void CacheAndLocal()
    {
        var clock = new Clock();
        var model = new Controlled();
        var port = new FakePort();
        using var engine = new TranslationEngine(model, port, new(Say: true), clock);
        Check(engine.Incoming(Say, "A", "軽減", 1) && engine.Incoming(Say, "B", "軽減", 2) &&
            !engine.Incoming(Say, "A", "軽減", 3), "duplicate filter before dispatch");
        engine.Incoming(Party, "C", "離席します");
        engine.Incoming(Party, "D", "散開");
        Pump(engine, () => model.Calls.Count >= 2);
        Check(!engine.Incoming(Say, "B", "軽減") && port.Local.Count == 0, "in-flight duplicate and local ordering");
        model["軽減"].Reply.SetResult("Mitigation");
        Pump(engine, () => port.Local.Count >= 3);
        Check(port.Lines[0].LogKind == 1 && port.Lines[1].LogKind == 2 && port.Lines[1].Speaker == "B" &&
            port.Lines[2].Translation == "I'll be AFK." && model.Calls.Count == 2, "in-flight cache reuse");
        clock.Advance(5);
        Check(engine.Incoming(Say, "A", "軽減", 4), "duplicate window expires");
        engine.Tick();
        Check(port.Local.Count == 3, "cache hit cannot overtake pending chat");
        model["散開"].Reply.SetResult("Spread");
        Pump(engine, () => port.Local.Count == 5);
        Check(port.Lines[3].Translation == "Spread" && port.Lines[4].LogKind == 4 &&
            model.Calls.Count == 2, "ordered cache hit uses current metadata");
    }

    private static void Failures()
    {
        var clock = new Clock();
        var model = new Controlled();
        var port = new FakePort();
        using var engine = new TranslationEngine(model, port, new(), clock);
        foreach (string text in new[] { "塔", "軽減", "散開", "頭割り" })
            engine.Incoming(Party, "A", text);
        Pump(engine, () => model.Calls.Count == 4);
        model["頭割り"].Reply.SetResult("Stack");
        model["散開"].Reply.SetCanceled();
        model["軽減"].Reply.SetException(new HttpRequestException("private body"));
        model["塔"].Reply.SetException(new TimeoutException("private body"));
        Pump(engine, () => port.Local.Count == 1);
        Check(port.Local.Single().Item3 == "Stack" && port.Errors.Single().Contains("timed out") &&
            !port.Errors.Single().Contains("private"), "failed and cancelled positions retire, safe notice");

        engine.Incoming(Party, "B", "遅い");
        Pump(engine, () => model.Calls.Count == 5);
        engine.Incoming(Party, "C", "離席");
        clock.Advance(15);
        engine.Tick();
        Check(model["遅い"].Token.IsCancellationRequested && port.Local.Count == 2,
            "hung request releases completed successor at timeout");
        model["遅い"].Reply.SetResult("Late");
        engine.Incoming(Party, "D", "遅れ");
        Pump(engine, () => model.Calls.Count == 6);
        clock.Advance(2);
        engine.Incoming(Party, "E", "ぽんこつ");
        clock.Advance(28);
        engine.Tick();
        Check(port.Local.Count == 3 && port.Local.Last().Item3 == "Klutz" &&
            model["遅れ"].Token.IsCancellationRequested, "expired head cannot hide valid successor");
        model["遅れ"].Reply.SetResult("Late");
    }

    private static void PriorityAndDisposal()
    {
        var clock = new Clock();
        var model = new Controlled();
        var port = new FakePort { ExpectedThread = Environment.CurrentManagedThreadId };
        using var engine = new TranslationEngine(model, port, new(), clock);
        for (int i = 0; i < 10; i++) engine.Incoming(Party, "A", $"塔{i}");
        Pump(engine, () => model.Calls.Count == 4);
        engine.TranslateListing("Leader", "募集");
        Check(engine.Outgoing(Party, "hello") && !engine.Outgoing(Party, "second"), "priority slot reserved once");
        Pump(engine, () => model.Calls.Count >= 5);
        Check(model.Calls.Count == 5 && model["hello"].Request.Direction == Direction.Outgoing,
            "outgoing starts while all incoming slots are full");
        model["hello"].Reply.SetResult("こんにちは");
        Pump(engine, () => port.Sent.Count == 1);
        model["塔3"].Reply.SetResult("Tower 3");
        Pump(engine, () => model.Calls.Count == 6);
        Check(model["募集"].Request.Context.Count == 0 && port.Local.Count == 0, "PF takes next incoming slot");
        model["募集"].Reply.SetResult("Recruiting");
        Pump(engine, () => port.Local.Count == 1 && model.Calls.Count == 7);
        Check(port.Local.Single().Item1 == PartyFinder && model.Active == 4, "manual PF independent of chat order");

        engine.Outgoing(Party, "cancel");
        Pump(engine, () => model.Calls.Count == 8);
        var pending = model.Calls.Where(c => !c.Reply.Task.IsCompleted).ToArray();
        engine.Dispose();
        engine.Dispose();
        Check(pending.Length == 5 && pending.All(c => c.Token.IsCancellationRequested) && !engine.HasOutgoing &&
            !engine.Incoming(Party, "B", "散開") && !engine.Outgoing(Party, "late"), "unload cancels every call");
        foreach (var call in pending) call.Reply.SetResult("遅い");
        Pump(engine, () => Volatile.Read(ref model.Active) == 0);
        engine.Tick();
        Check(port.Sent.Count == 1 && port.Local.Count == 1 && port.Errors.Count == 1 && model.Calls.Count == 8,
            "no buffered results, errors, sends or dispatch after disposal");
    }

    private sealed class HttpClock : TimeProvider
    {
        public int Seconds;
        public int DateReads;
        public override long GetTimestamp() => Seconds * TimestampFrequency;
        public override DateTimeOffset GetUtcNow()
        {
            DateReads++;
            return DateTimeOffset.UnixEpoch.AddSeconds(Seconds);
        }
    }

    private sealed class RateHandler : HttpMessageHandler
    {
        public int Calls;
        public RetryConditionHeaderValue? Retry;
        public bool Limited = true;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = Limited
                ? new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("private") }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                    """{"status":"completed","output":[{"type":"message","content":[{"type":"output_text","text":"Mitigation"}]}]}""") };
            response.Headers.RetryAfter = Retry;
            Interlocked.Increment(ref Calls);
            return Task.FromResult(response);
        }
    }

    private static void RateLimits()
    {
        var clock = new HttpClock();
        var port = new FakePort();
        var handler = new RateHandler { Retry = new(DateTimeOffset.UnixEpoch.AddSeconds(5)) };
        using var http = new HttpClient(handler);
        var api = new OpenAiTranslator(http, () => "fake-key", "fake-model");
        using var engine = new TranslationEngine(api, port, new(), clock);
        engine.Incoming(Party, "A", "軽減");
        engine.Incoming(Party, "B", "離席します");
        Pump(engine, () => clock.DateReads > 0);
        engine.Incoming(Party, "C", "散開");
        clock.Seconds = 4;
        for (int i = 0; i < 10; i++) engine.Tick();
        Check(handler.Calls == 1 && port.Local.Count == 0, "HTTP-date delays retry and new work");
        handler.Limited = false;
        clock.Seconds = 5;
        Pump(engine, () => port.Local.Count == 3);
        Check(handler.Calls == 3 && port.Errors.Count == 0 && port.Lines[1].Speaker == "B",
            "resume parallel work after shared cooldown in original order");

        handler.Limited = true;
        handler.Retry = new(TimeSpan.FromSeconds(3));
        engine.Outgoing(Party, "hello");
        Pump(engine, () => !engine.HasOutgoing);
        Check(port.Errors.Single().Contains("429") && !port.Errors.Single().Contains("private") &&
            port.Sent.Count == 0 && handler.Calls == 4, "no automatic send retry, safe message");
        engine.Incoming(Party, "D", "ぽんこつ");
        engine.Incoming(Party, "E", "次の塔");
        clock.Seconds = 7;
        engine.Tick();
        Check(port.Local.Count == 4 && handler.Calls == 4, "delta cooldown still allows local results");
        handler.Retry = new(DateTimeOffset.UnixEpoch.AddSeconds(10));
        clock.Seconds = 8;
        Pump(engine, () => clock.DateReads == 2);
        handler.Retry = null;
        clock.Seconds = 10;
        Pump(engine, () => port.Errors.Count == 2);
        Check(handler.Calls == 6 && port.Errors.Last().Contains("429"), "one bounded automatic retry");

        // The third consecutive limit gives a four-second fallback.
        engine.TranslateListing("P", "募集");
        clock.Seconds = 13;
        engine.Tick();
        Check(handler.Calls == 6, "missing header uses exponential fallback");
        clock.Seconds = 14;
        Pump(engine, () => port.Errors.Count == 3);
        for (int step = 1; step <= 2; step++)
        {
            engine.TranslateListing("P", "募集");
            clock.Seconds += 7;
            engine.Tick();
            Check(handler.Calls == 6 + step, "fallback waits eight seconds");
            if (step == 2) handler.Retry = new(TimeSpan.FromSeconds(120));
            clock.Seconds++;
            Pump(engine, () => port.Errors.Count == 3 + step);
        }
        engine.Incoming(Party, "F", "時計");
        engine.Incoming(Party, "G", "とんかつ");
        engine.Tick();
        Check(handler.Calls == 9 && port.Local.Last().Item2 == "G", "long Retry-After releases blocked positions");
        clock.Seconds = 75;
        engine.Outgoing(Party, "again");
        engine.Tick();
        Check(!engine.HasOutgoing && handler.Calls == 9 && port.Errors.Last().Contains("429"),
            "no request before a long provider deadline");
    }
}

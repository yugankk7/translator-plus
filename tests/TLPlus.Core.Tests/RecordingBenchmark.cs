using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using TLPlus.Core;

// Optional, synthetic load test. Keep wall-clock comparisons out of normal CI assertions.
internal static class RecordingBenchmark
{
    public static void Run(bool enabled)
    {
        ThreadPool.GetMinThreads(out int workers, out int io);
        ThreadPool.SetMinThreads(Math.Max(workers, 8), io);
        var root = Directory.CreateTempSubdirectory("TLPlusBench-");
        try
        {
            using var http = new HttpClient(new DelayedHttp());
            var api = new OpenAiTranslator(http, () => "test-key", "gpt-4.1-mini");
            var port = new Port();
            using var writer = enabled
                ? new RecordingWriter(new RecordingStore(root.FullName), "test", new(), TimeProvider.System) : null;
            using var engine = new TranslationEngine(api, port, new(), TimeProvider.System);
            engine.SetRecorder(writer);
            var ticks = new List<double>();
            int accepted = 0;
            double Pump(int target)
            {
                var sw = Stopwatch.StartNew();
                while (port.Count < target)
                {
                    if (sw.Elapsed.TotalSeconds > 60) throw new TimeoutException("Translation delivery stalled");
                    long now = Stopwatch.GetTimestamp();
                    while (accepted < target && accepted - port.Count < 32)
                    {
                        int i = accepted++;
                        port.Times.Enqueue(Stopwatch.GetTimestamp());
                        string text = (i % 3) switch
                        {
                            0 => $"D1は{i}番の塔かも",
                            1 => $"次は頭割りでお願いします{i}",
                            _ => $"軽減を入れてください{i}"
                        };
                        if (!engine.Incoming(ChatChannel.Party, "Example", text)) throw new Exception("Unexpected skip");
                    }
                    engine.Tick();
                    ticks.Add(Stopwatch.GetElapsedTime(now).TotalMicroseconds);
                    Thread.Sleep(1);
                }
                return sw.Elapsed.TotalSeconds;
            }
            Pump(200);
            ticks.Clear();
            port.Latency.Clear();
            using var process = Process.GetCurrentProcess();
            var cpu = process.TotalProcessorTime;
            double seconds = Pump(2200);
            double cpuSeconds = (process.TotalProcessorTime - cpu).TotalSeconds;
            ticks.Sort();
            port.Latency.Sort();
            Console.WriteLine($"Recording {enabled}, {2000 / seconds:F1} jobs/s, P95 {port.Latency[1900]:F2} ms, " +
                $"P99 tick {ticks[(int)(ticks.Count * 0.99)]:F1} us, CPU {cpuSeconds:F3} s");
            if (writer == null) return;
            // This test harness runs outside Dalamud. Only the harness waits for drainage.
            writer.Dispose();
            writer.Completion.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            var files = root.GetFiles("*.gz", SearchOption.AllDirectories);
            long raw = 0;
            foreach (var file in files)
            {
                using var stream = new GZipStream(file.OpenRead(), CompressionMode.Decompress);
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                raw += buffer.Length;
            }
            Console.WriteLine($"Saved {writer.Saved}, dropped {writer.Dropped}, {files.Length} files, " +
                $"{raw} raw bytes, {writer.Written} compressed bytes (includes warmup)");
            if (writer.Saved != 2200 || writer.Dropped != 0 || files.Length >= 22)
                throw new Exception("Unexpected loss or small recording batches");
        }
        finally { root.Delete(true); }
    }

    private sealed class DelayedHttp : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken ct)
        {
            using var request = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
            using var input = JsonDocument.Parse(request.RootElement.GetProperty("input").GetString()!);
            string text = input.RootElement.GetProperty("source").GetString()!;
            int i = int.Parse(System.Text.RegularExpressions.Regex.Matches(text, "[0-9]+").Last().Value);
            string answer = (i % 3) switch
            {
                0 => $"D1 might take tower {i}",
                1 => $"Please stack next {i}",
                _ => $"Please use mitigation {i}"
            };
            await Task.Delay(5, ct);
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent($$$$"""
                    {"model":"gpt-4.1-mini","status":"completed","output":[{"type":"message","status":"completed","content":[{"type":"output_text","text":"{{{{answer}}}}"}]}],"usage":{"input_tokens":625,"output_tokens":11,"input_tokens_details":{"cached_tokens":0},"output_tokens_details":{"reasoning_tokens":0}}}
                    """)
            };
        }
    }

    private sealed class Port : IChatPort
    {
        public int Count;
        public readonly Queue<long> Times = new();
        public readonly List<double> Latency = [];
        public void ShowLocal(LocalTranslation line)
        {
            Count++;
            Latency.Add(Stopwatch.GetElapsedTime(Times.Dequeue()).TotalMilliseconds);
        }
        public void ShowError(string message) => throw new Exception(message);
        public void SendExplicit(ChatChannel destination, string translation) => throw new Exception("Unexpected send");
    }
}

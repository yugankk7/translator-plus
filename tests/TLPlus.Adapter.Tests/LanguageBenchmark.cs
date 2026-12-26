using System.Diagnostics;
using System.Text;
using TLPlus;
using TLPlus.Core;

// Synthetic, offline component measurements. Native ImGui rendering needs the game.
internal static class LanguageBenchmark
{
    private static int sink;
    private static void Measure(string operation, int samples, Func<int> exercise)
    {
        for (int i = 0; i < Math.Min(50, samples); i++) sink += exercise();
        var times = new double[samples];
        using var process = Process.GetCurrentProcess();
        var startCpu = process.TotalProcessorTime;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < samples; i++)
        {
            long start = Stopwatch.GetTimestamp();
            sink += exercise();
            times[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        var elapsed = process.TotalProcessorTime - startCpu;
        Array.Sort(times);
        Console.WriteLine($"{operation,-16} median {times[samples/2],9:F2} us  p95 {times[samples*95/100],9:F2} us  " +
            $"{allocated/samples,10} B/op   CPU {elapsed.TotalMilliseconds,7:F1} ms / {samples}");
    }

    internal static void Run()
    {
        string[] seeds = ["連携", "塔順", "練習法", "集合点", "配置", "散開順", "南北", "中央", "合図", "時計"];
        const string text = "連携0 / 塔順1 / 練習法2 / 集合点3 / 配置4　１飯で練習";
        foreach (int n in new[] { 50, 250, 1000, 2000, 5000 })
        {
            var rules = Enumerable.Range(0, n).Select(i =>
            {
                string term = seeds[i % seeds.Length] + i;
                return new LanguageRule(Guid.NewGuid().ToString("N"), $"{term}|{term}式|{term}法|Pattern{i}", $"Preset {i}");
            }).ToArray();
            var book = new LanguageBook(rules);
            string json = LanguageStorage.Save(book)!;
            int Match(string input) => book.Select(input.Normalize(NormalizationForm.FormKC), ChatChannel.PartyFinder,
                Direction.Incoming, "auto", "English", []).Hints.Length;
            if (Match(text) != 5) throw new Exception("Unexpected matching count");
            Console.WriteLine($"{n} glossary rows, {n*4} aliases, 5 matches, {json.Length} saved characters");
            Measure("build", 21, () => new LanguageBook(rules).Rules.Length);
            Measure("load", 21, () => LanguageStorage.Load(json, out _).Rules.Length);
            Measure("save", 21, () => LanguageStorage.Save(book)!.Length);
            Measure("toggle all", 100, () => book.Toggle(false).Booklets.Count);
            var candidate = rules[^1] with { Id = Booklet.NewId() };
            Measure("duplicate", 100, () => book.Overlaps(candidate).Count());
            Measure("short miss", 500, () => Match("おつかれさまです"));
            Measure("listing", 500, () => Match(text));
            string longText = text.PadRight(980, 'あ');
            Measure("long listing", 100, () => Match(longText));
            string repeated = new string('P', 980);
            Measure("shared prefix", 100, () => Match(repeated));
            Measure("filter", 50, () => LanguageEditor.Filter(book, false, "preset 1", 0, 0, 0).Length);
        }
        GC.KeepAlive(sink);
    }
}

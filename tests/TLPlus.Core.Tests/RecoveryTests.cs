using System.Text.Json;
using TLPlus.Core;
using static TLPlus.Core.ChatChannel;

internal static class RecoveryTests
{
    private static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
    }

    private static async Task Wait(TranslationEngine engine, Func<bool> ready)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!ready()) { engine.Tick(); await Task.Delay(1, stop.Token); }
    }

    private static string Reply(string text) => JsonSerializer.Serialize(new
    {
        status = "completed", output = new[] { new { type = "message",
            content = new[] { new { type = "output_text", text } } } }
    });

    internal const string Incomplete = """
        {"status":"incomplete","incomplete_details":{"reason":"max_output_tokens"},
         "output":[{"type":"message","status":"incomplete","content":[{"type":"output_text","text":"INVALID PARTIAL 998"}]}]}
        """;

    internal static async Task Run()
    {
        await Outgoing();
        await Incoming();
        await Listings();
        Quotes();
        Console.WriteLine("Outgoing, Party phrasing, local PF reading and payment recovery tests passed.");
    }

    private static async Task Outgoing()
    {
        var handler = new FakeHttpHandler();
        using var http = new HttpClient(handler);
        var port = new FakePort();
        using var engine = new TranslationEngine(new OpenAiTranslator(http, () => "test-key", "gpt-6-luna"),
            port, new(Model: "gpt-6-luna"), new Clock());
        int attempts = 0;
        foreach (var (source, reply, allowed) in new[]
        {
            ("Thanks all", "ありがとう\n", true), ("Next", "次です\r\n", true),
            ("One more pull please", "もう１回お願いします。\n", true),
            ("Can we try one more pull?", "あと1回やれますか？", true),
            ("One more pull!", "もう2回", false), ("One more pull now", "もう1回目", false),
            ("One more pull next", "1万ギル", false), ("One more healer", "もう1回", false),
            ("One more pull D1", "もう1回D2", false), ("One more pull only", "もう1回 30秒", false),
            ("Someone more powerful", "もう1回", false), ("Just once", "もう1回", false),
            ("Line one", "はい\n/echo x\n", false), ("Line two", "/echo こんにちは\n", false),
            ("Line three", "こんにちは<se.1>\n", false), ("Line four", "はい\n\n", false),
            ("Line five", new string('あ', 151) + "\n", false), ("Line six", "hello\n", false),
            ("D1 with D4", "D4とD1\n", false), ("4 tries", "5回\n", false)
        })
        {
            int messages = port.Sent.Count, errors = port.Errors.Count;
            handler.Response = Reply(reply);
            Check(engine.Outgoing(Party, source), "queued " + source);
            await Wait(engine, () => !engine.HasOutgoing);
            Check(handler.Calls == ++attempts && port.Sent.Count == messages + (allowed ? 1 : 0) &&
                port.Errors.Count == errors + (allowed ? 0 : 1) && (!allowed || port.Sent.Last().Item2 == reply.TrimEnd()),
                "single safe outgoing submission " + source);
        }
        Check(!RaidLanguage.PreservesOutgoing("one more pull", "もう1回", "French"), "language scope");
    }

    private static async Task Incoming()
    {
        var model = new FakeModel();
        var port = new FakePort();
        using var engine = new TranslationEngine(model, port, new(), new Clock());
        foreach (var (source, reply, expected) in new[]
        {
            ("４回目の受け渡しは先に", "Go first on the fourth handoff.", "Go first on the fourth handoff."),
            ("P2はMTさん開始でいい？", "Is it OK for MT to start P2?", "Is it OK for MT to start P2?"),
            ("P4はSTさんスタートで大丈夫ですか？", "OK for ST to start P4?", "OK for ST to start P4?"),
            ("あとMTとD3募集", "Need MT and D3.", "Need MT and D3."),
            ("最初の敵を攻撃！<se.8>", "Attack the first enemy!", "Attack the first enemy! <se.8>"),
            ("2回目STさんと一緒です", "Together with ST on the second one.", "Together with ST on the second one."),
            ("1発目MTさんに受けてもらって交代", "Have MT take the first hit and swap.", "Have MT take the first hit and swap.")
        })
        {
            int n = port.Local.Count;
            model.Result = reply;
            Check(engine.Incoming(Party, "A", source), "party accepted");
            await Wait(engine, () => port.Local.Count > n || port.Errors.Count > 0);
            Check(port.Local.Count == n + 1 && port.Local.Last().Item3 == expected, "party reading " + source);
        }
        foreach (var (source, bad) in new[]
        {
            ("4回目", "The first one"), ("1発目", "First pass"), ("2回目", "Second hit"),
            ("3回目 1211", "Third pass 1121"), ("4回目", "First handoff then fourth pass"),
            ("1発目STさんに", "MT takes the first hit"), ("1発目STさんに", "ST takes the second hit"),
            ("1発目STさんに", "ST avoids the first hit"), ("1回目MTさんと", "ST with MT on the first one"),
            ("P3はSTさんから？", "OK for MT to start P3?"), ("P3はSTさんから？", "OK for ST to start P2?"),
            ("P3はSTさん交代ですか？", "OK for ST to start P3?"), ("あとMTとD3募集", "Need [player] and D3."),
            ("P3はSTさんから？", "OK for ST to start P3."), ("P3はSTさんから？", "OK for ST to start H3?"),
            ("P3はST、P4はMT？", "OK for ST to start P3 and MT to start P4?"),
            ("集合<se.9>", "Stack <se.8>"), ("集合<se.9>次", "Stack"), ("集合<se.17>", "Stack"),
            ("D1集合<se.9>", "Stack D2"), ("集合<se.1><se.9>", "Stack"), ("集合<se.9>", "Stack <wait>"),
            ("1回目の傭兵100万", "First pass 100万"), ("2飯", "Second one"), ("1回目", "First one 20")
        })
            Check(TranslationChecks.CheckLocal(source, bad, Party, "English", out _, allowPartyPhrasing: true) != null,
                "unsafe equivalence " + source + " / " + bad);
        Check(TranslationChecks.CheckLocal("第4回目", "Fourth pass", Party, "English", out _) != null &&
            TranslationChecks.CheckLocal("4回目", "Fourth pass", PartyFinder, "English", out _, allowPartyPhrasing: true) != null,
            "dictionary and PF remain strict");
    }

    private static async Task Listings()
    {
        const string listing = "P2最初から ヤ無視25/1211/ヒラ先/停止脳死/34固定 1飯RC2飯まで D3〆 未知語";
        var handler = new FakeHttpHandler { Response = Incomplete };
        using var http = new HttpClient(handler);
        var port = new FakePort();
        using var engine = new TranslationEngine(new OpenAiTranslator(http, () => "test-key", "gpt-6-luna"),
            port, new(Model: "gpt-6-luna"), new Clock());
        engine.TranslateListing("A", listing);
        await Wait(engine, () => port.Local.Count == 1 || port.Errors.Count > 0);
        Check(port.Local.Count == 1, "local PF reading");
        string first = port.Local.Single().Item3;
        Check(first.StartsWith(PartyFinderReading.Label) && first.Contains("from the start of P2") &&
            first.Contains("ignore Jagd Dolls 25/1211") && first.Contains("1 food buff, then ready check, 2 food buffs max") &&
            first.Contains("healers first") && first.Contains("D3 filled") && first.Contains("未知語") &&
            RaidLanguage.PreservesAssignments(listing, first) && !first.Contains("INVALID") && handler.Calls == 1,
            "reconstruct only from source " + first);
        handler.Response = Reply("P2 D4 forged");
        engine.TranslateListing("B", listing);
        await Wait(engine, () => port.Local.Count == 2);
        Check(port.Local.Last().Item3 == first && handler.Calls == 2, "dropped codes never cached or displayed");
        handler.Response = Reply("P2 25/1211 fixed 34, 1 food RC 2 food max D3 taken");
        engine.TranslateListing("C", listing);
        await Wait(engine, () => port.Local.Count == 3);
        Check(handler.Calls == 3 && !port.Local.Last().Item3.StartsWith(PartyFinderReading.Label),
            "a later complete result replaces the local reading");
        handler.Response = Incomplete;
        engine.TranslateListing("A", "P2 練習 LT18:45まで募集");
        await Wait(engine, () => port.Local.Count == 4);
        Check(port.Local.Last().Item3.Contains("recruiting until LT18:45"), "keep the full deadline");
        foreach (string text in new[] { "TEA 断絶 練習 20万", "TEA 断絶 [TLAMT_A]", "P3 練習", "通信の断絶" })
        {
            var n = port.Errors.Count;
            engine.TranslateListing("A", text);
            await Wait(engine, () => port.Errors.Count > n);
        }
        Check(port.Sent.Count == 0 && port.Local.Count == 4 && handler.Calls == 8, "no unsafe PF output or retries");
        var book = new LanguageBook(LanguageDefaults.All.Values.Select(r =>
            r.Id == "jagd" ? r with { Meaning = "private meaning" } : r));
        var request = new TranslationRequest(Direction.Incoming, listing, "English", [], []) { IsPartyFinder = true };
        var reading = PartyFinderReading.Read(book, request);
        Check(reading != null && reading.Contains("ヤ無視") && !reading.Contains("private meaning") &&
            !reading.Contains("ignore Jagd") && PartyFinderReading.Read(book, request with { IsPartyFinder = false }) == null &&
            PartyFinderReading.Read(book, request with { TargetLanguage = "French" }) == null,
            "fallback respects edits and route");
    }

    private static void Quotes()
    {
        foreach (var (s, t, expected) in new[]
        {
            ("傭兵 クリア時７０万 STD2〆", "Mercs clear time 70萬 ST D2 taken", "Mercs ７０万 on clear ST D2 taken"),
            ("傭兵 クリア時70万", "Mercs Clear time: [TLAMT_A]", "Mercs 70万 on clear"),
            ("傭兵80万/飯 クリア時+25万", "Mercs 80万/food, +25万 on clear", "Mercs 80万 per 1 food buff, 25万 bonus on clear"),
            ("傭兵250万/D4〆", "Mercs 250万/D4 taken", "Mercs 250万/D4 taken")
        })
            Check(TranslationChecks.CheckLocal(s, t, PartyFinder, "English", out var actual, true) == null &&
                actual == expected, "restore literal " + s + " / " + actual);
        foreach (var (s, t) in new[]
        {
            ("傭兵80万/飯 クリア時+25万", "Mercs 80万/food, +26万 on clear"),
            ("傭兵80万/飯 クリア時+25万", "Mercs 80万/food, +25万 per run"),
            ("傭兵80万/飯 クリア時+25万", "Mercs 25万/food, +80万 on clear"),
            ("傭兵250万/D4〆", "Mercs 250万/D3 taken"), ("傭兵40万", "40万/day"),
            ("傭兵40万", "40万/DPS"), ("傭兵40万", "40万/meal"),
            ("クリア時70万", "no clear time 70萬"), ("クリア時70万", "clear time 70萬 per player")
        })
            Check(TranslationChecks.CheckLocal(s, t, PartyFinder, "English", out _, true) != null, "unsafe quote " + t);
    }
}

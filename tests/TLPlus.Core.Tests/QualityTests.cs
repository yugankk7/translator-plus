using System.IO.Compression;
using System.Text.Json;
using TLPlus.Core;
using static TLPlus.Core.ChatChannel;

// Synthetic evidence for deterministic behavior. A canned response only tests
// the parser, validation and recorder, never a model's language proficiency.
internal static class QualityTests
{
    private static readonly (string Source, string English)[] Reassurance =
    [
        ("どまです！", "No worries!"), ("どま～", "No worries~"), ("どまー", "No worries~"),
        ("どまい！", "No worries!"), ("どまい", "No worries"), ("どまどま", "No worries, no worries!"),
        ("どまです～", "No worries~"), ("どまですー", "No worries~"), ("どまｗ", "No worries lol"),
        ("どまです", "No worries"), ("どま", "No worries"), ("どま！", "No worries!"),
        ("どんまい", "No worries"), ("どんまい！", "No worries!"), ("ドンマイ", "No worries"),
        ("どんまいです", "No worries"), ("どまですｗ", "No worries lol"),
        ("どんまいどんまい！！", "No worries, no worries!!"), ("どんまい～", "No worries~"),
        ("　と\u3099まです! ", "No worries!"), ("どま〜", "No worries~"), ("どま~", "No worries~"),
        ("どまですwww", "No worries lol"), ("どまｗｗ", "No worries lol"), ("ﾄﾞﾝﾏｲ!", "No worries!")
    ];

    private static void Check(bool ok, string test)
    {
        if (!ok) throw new Exception(test);
    }

    public static async Task Run()
    {
        var root = Directory.CreateTempSubdirectory("TLPlusQuality-");
        try
        {
            Phrases(Path.Combine(root.FullName, "off"), null);
            await Recorded(Path.Combine(root.FullName, "on"), (path, writer) =>
            {
                Phrases(path, writer);
                return Task.CompletedTask;
            }, CheckLocalRows);
            await ScopeAndOrder();
            await Glossary();
            await Parser();
            await Recorded(Path.Combine(root.FullName, "diagnostics"), Diagnostics, CheckDiagnostics);
        }
        finally { root.Delete(true); }
        Console.WriteLine("Party dictionary, scoped glossary, response handling and diagnostic regression tests passed.");
    }

    private static async Task Until(TranslationEngine engine, Func<bool> done)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!done())
        {
            engine.Tick();
            await Task.Delay(1, timeout.Token);
        }
    }

    private static async Task Recorded(string folder, Func<string, RecordingWriter, Task> exercise,
        Action<JsonElement[]> verify)
    {
        using var writer = new RecordingWriter(new RecordingStore(folder), "1.3.2", new(), TimeProvider.System);
        try { await exercise(folder, writer); }
        finally
        {
            writer.Dispose();
            await writer.Completion;
        }
        Check(writer.Dropped == 0, "no lost diagnostic records");
        var file = Directory.GetFiles(folder, "*.jsonl.gz", SearchOption.AllDirectories).Single();
        using var stream = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
        using var reader = new StreamReader(stream);
        verify(reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1)
            .Select(s => JsonSerializer.Deserialize<JsonElement>(s)).ToArray());
    }

    private static void Phrases(string path, RecordingWriter? writer)
    {
        var model = new FakeModel();
        var port = new FakePort();
        var clock = new Clock();
        using var engine = new TranslationEngine(model, port, new(), clock);
        engine.SetRecorder(writer);

        // Seed a conflicting entry without adding a test hook to the live engine.
        // Normal operation can never populate this key once it resolves locally.
        var field = typeof(TranslationEngine).GetField("memory",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var memory = (SessionMemory)field.GetValue(engine)!;
        var key = SessionMemory.CacheKey(Party, new(Direction.Incoming, "どまです！", "English", [], [], "Japanese"));
        memory.Store(key, "stale");
        foreach (var (source, expected) in Reassurance)
        {
            Check(engine.Incoming(Party, "Synthetic", source), "accepted standalone " + source);
            engine.Tick();
            Check(port.Local.Last().Item3 == expected, "exact standalone " + source);
        }
        Check(memory.Find(key) == "stale" && model.Requests.IsEmpty && port.Errors.Count == 0 &&
            port.Local.Count == Reassurance.Length && port.Sent.Count == 0, "dictionary bypasses cache and API");
        if (writer == null)
            Check(!Directory.Exists(path) && engine.RecordingSession == Guid.Empty, "no recording when disabled");
    }

    private static void CheckLocalRows(JsonElement[] rows)
    {
        Check(rows.Length == Reassurance.Length && rows.Select((row, i) =>
            row.GetProperty("final").GetProperty("source").GetString() == "local_dictionary" &&
            row.GetProperty("final").GetProperty("outcome").GetString() == "displayed" &&
            row.GetProperty("candidate").GetString() == Reassurance[i].English &&
            row.GetProperty("attempts").GetArrayLength() == 0 && !row.TryGetProperty("request", out _) &&
            !row.GetProperty("redacted").GetBoolean()).All(ok => ok), "every recorded phrase has local origin");
    }

    private static async Task ScopeAndOrder()
    {
        var port = new FakePort();
        var model = new FakeModel { IncomingGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        using var engine = new TranslationEngine(model, port, new(Scope: IncomingScope.AllPlayers), new Clock());
        engine.Incoming(Party, "A", "待って");
        engine.Incoming(Party, "B", "どまです！");
        Check(!engine.Incoming(Party, "B", "どまです！") && engine.Incoming(Party, "C", "どまです！"),
            "deduplicate by speaker");
        await Until(engine, () => model.Requests.Count == 1);
        Check(port.Local.Count == 0, "no passing the slow line");
        model.IncomingGate.SetResult("Wait");
        await Until(engine, () => port.Local.Count == 3);
        Check(port.Local.SequenceEqual([(Party, "A", "Wait"), (Party, "B", "No worries!"),
            (Party, "C", "No worries!")]) && model.Requests.Count == 1, "ordered local delivery");

        string[] misses = ["どまってどういう意味？", "どまじゃない", "どまです！次いこう",
            "ドマ城", "「どまです！」", "どまですか？", "ドマ", "土間", "どまい？", "どまです!w?"];
        foreach (var miss in misses) engine.Incoming(Party, "A", miss);
        foreach (var channel in new[] { Say, Shout, Cwls1 }) engine.Incoming(channel, "A", "どまです！");
        await Until(engine, () => port.Local.Count == 3 + misses.Length + 3);
        Check(model.Requests.Count == 1 + misses.Length + 3 &&
            port.Local.Skip(3).All(line => line.Item3 == "Wait"), "no substring or channel leaks");
        model.Result = "テスト";
        engine.Outgoing(Party, "どまです！");
        await Until(engine, () => !engine.HasOutgoing);
        Check(port.Sent.Single() == (Party, "テスト") && model.Requests.Last().Direction == Direction.Outgoing,
            "explicit commands remain model translations");
        engine.TranslateListing("Recruiter", "どまです！");
        await Until(engine, () => port.Local.Last().Item1 == PartyFinder);
        Check(port.Local.Last().Item3 == "テスト", "manual listing bypasses Party table");
        using var other = new TranslationEngine(model, port, new(ReadLanguage: "French"), new Clock());
        other.Incoming(Party, "A", "どまです！");
        await Until(other, () => model.Requests.Last().TargetLanguage == "French");
        other.Incoming(Party, "A", "アムレン");
        await Until(other, () => model.Requests.Last().Text == "アムレン");
        Check(model.Requests.Last().Glossary.Single().Contains("Arm's Length"), "shared terms for French");
    }

    private static async Task Glossary()
    {
        static string[] Hints(string text, params string[] context)
        {
            return LanguageBook.Default.Select(text.Normalize(System.Text.NormalizationForm.FormKC), Party,
                Direction.Incoming, "Japanese", "English", context).Hints;
        }
        foreach (var (text, hint) in new[]
        {
            ("アムレン", "Arm's Length"), ("アームズレングス", "Arm's Length"),
            ("ｱﾑﾚﾝ不発", "Arm's Length"), ("絶アレキ", "The Epic of Alexander"),
            ("ナイサイ", "Nisi"), ("ヘタピＴ", "clumsy tank"), ("ヘタピ", "clumsy"),
            ("手を攻撃した", "attack the hand"), ("タンヒラ", "tanks and healers"), ("ヒラ", "healer")
        })
            Check(Hints(text).Single().Contains(hint), "only relevant hint for " + text);

        foreach (var text in new[] { "手", "相手を攻撃", "ヒラメ", "ヒラヒラ", "ナイサイダー",
            "断絶", "時間停止", "どまじゃない", "ドマ城", "アムレンジャー", "P3 断絶" })
            Check(Hints(text).Length == 0, "unwarranted glossary hint for " + text);
        Check(Hints("アムレンとアームズレングス").Length == 1, "avoid duplicate hints");
        Check(Hints("断絶", "次はＰ３").Length == 0 && Hints("断絶", "STEAM").Length == 0 &&
            Hints("通信断絶", "絶アレキ").Length == 0 && Hints("通信の断絶", "TEA").Length == 0 &&
            Hints("雑談", "絶アレキで断絶").Length == 0,
            "ambiguous context cannot force a mechanic");
        Check(Hints("断絶", "絶アレキ").Single().Contains("Wormhole Formation") &&
            Hints("断絶きた", "真心", "Ｐ３").Single().Contains("Wormhole Formation") &&
            Hints("時間停止", "TEA").Single().Contains("Temporal Stasis"), "bounded encounter evidence");

        var model = new FakeModel();
        var port = new FakePort();
        using var engine = new TranslationEngine(model, port, new(), new Clock());
        engine.Incoming(Party, "A", "絶アレキ");
        engine.Incoming(Party, "B", "アムレン");
        engine.Incoming(Party, "C", "次の断絶");
        await Until(engine, () => port.Local.Count == 3);
        var shortLine = model.Requests.Single(r => r.Text == "アムレン");
        var reference = model.Requests.Single(r => r.Text == "次の断絶");
        Check(shortLine.Context.Count == 0 && shortLine.Glossary.Count == 1 &&
            reference.Context.Count == 2 && reference.Glossary.Single().Contains("Wormhole"),
            "context selected before adding English hints");
        engine.TranslateListing("Recruiter", "ナイサイ/時間停止/断絶");
        await Until(engine, () => port.Local.Count == 4);
        var listing = model.Requests.Last();
        Check(listing.Context.Count == 0 && listing.Glossary.Count == 3 &&
            listing.Glossary.Any(h => h.Contains("Temporal Stasis")) &&
            listing.Glossary.Any(h => h.Contains("Wormhole")), "PF evidence is self-contained");
        model.Result = "テスト";
        engine.Outgoing(Party, "アムレン");
        await Until(engine, () => !engine.HasOutgoing);
        Check(model.Requests.Last().Glossary.Single().Contains("Arm's Length"), "shared outgoing term");
    }

    private static string Body(string text, string status = "completed") => JsonSerializer.Serialize(new
    {
        status, output = new[] { new { type = "message", status,
            content = new[] { new { type = "output_text", text } } } }
    });

    private static async Task Parser()
    {
        var handler = new FakeHttpHandler();
        using var http = new HttpClient(handler);
        var api = new OpenAiTranslator(http, () => "test-key", "test-model");
        var request = new TranslationRequest(Direction.Incoming, "挨拶", "English", [], [], "Japanese");
        foreach (string ending in new[] { "\n", "\r\n" })
        {
            handler.Response = Body("Hello!" + ending);
            Check(await api.TranslateAsync(request, default) == "Hello!", "single incoming terminal line ending");
            Check(await api.TranslateAsync(request with { Direction = Direction.Outgoing }, default) == "Hello!",
                "single outgoing terminal line ending");
        }
        foreach (var invalid in new[] { "", " ", "\r\n", "  \n", "a\rb", "a\nb", "a\r\nb", "a\n\n",
            "a\r\n\r\n", "a\r", "a\n ", "a\u2028", "a\t\n", "a\0", "a\u200b\n", "a\n/echo x\n",
            new string('a', 1501) + "\n" })
        {
            await Reject(request, Body(invalid));
            await Reject(request with { Direction = Direction.Outgoing }, Body(invalid));
        }
        await Reject(request, Body("Partial\n", "incomplete"));
        await Reject(request with { Direction = Direction.Outgoing }, Body("Partial\n", "incomplete"));

        async Task Reject(TranslationRequest input, string body)
        {
            handler.Response = body;
            try { await api.TranslateAsync(input, default); }
            catch (InvalidOperationException) { return; }
            throw new Exception("unsafe or incomplete response accepted");
        }

        foreach (var (before, after) in new[]
        {
            ("D1 D2", "D2 D1"), ("H1 H2", "H1"), ("MT ST", "ST MT"), ("MT", "main tank"),
            ("ST", "off-tank"), ("D1", "D2"), ("2回", "3 times"), ("1飯", "one food buff"),
            ("1飯", "food buff"), ("3.5%", "35%"), ("P3 1211", "P3 1121")
        })
            Check(!RaidLanguage.PreservesAssignments(before, after), "assignment mismatch " + before);
        Check(RaidLanguage.PreservesAssignments("Ｄ１ Ｈ２ ＭＴ １飯", "D1 H2 MT 1 food buff"),
            "equivalent full-width digits and roles");
        handler.Response = Body("H2 takes 2\r\n");
        var port = new FakePort();
        using var engine = new TranslationEngine(api, port, new(), new Clock());
        engine.Incoming(Party, "A", "H1は2番");
        await Until(engine, () => port.Errors.Count == 1);
        Check(port.Local.Count == 0 && port.Errors.Single().Contains("Numbers or roles changed"),
            "normalization cannot bypass validation");
    }

    private static async Task Diagnostics(string _, RecordingWriter writer)
    {
        var handler = new FakeHttpHandler();
        using var http = new HttpClient(handler);
        var port = new FakePort();
        var clock = new Clock();
        using var engine = new TranslationEngine(new OpenAiTranslator(http, () => "sk-private", "test-model"),
            port, new(Scope: IncomingScope.AllPlayers, IncludeTells: true), clock);
        engine.SetRecorder(writer);
        async Task Incoming(ChatChannel channel, string text, string reply)
        {
            var count = port.Local.Count;
            handler.Response = Body(reply);
            Check(engine.Incoming(channel, "Synthetic", text), "accepted synthetic diagnostic input");
            await Until(engine, () => port.Local.Count == count + 1 || port.Errors.Count > 0);
            Check(port.Errors.Count == 0, "unexpected validation failure in synthetic diagnostic input");
            Check(port.Local.Last().Item3 == reply.Trim(), "unchanged live wording");
        }
        const string label = "\uE0BBLooking for Party (Example Hero)";
        await Incoming(Tell, "個人用テル", "private tell");
        await Incoming(Shout, "募集です" + label, "Recruiting Example Hero and EXAMPLE HERO\r\n");
        Check(handler.LastSource == "募集です" + label, "live request retains visible PF text");
        await Incoming(Party, "参加" + label, "Join Looking for Party (Example Hero)");
        await Incoming(Party, "次はお願い", "Ask Example Hero");
        Check(handler.LastContext.Contains("参加" + label), "live context unaffected");
        handler.Response = Body("Example Heroに聞きます");
        engine.Outgoing(Party, "Ask Example Hero", "  Ask Example Hero");
        await Until(engine, () => !engine.HasOutgoing);
        Check(port.Sent.Single().Item2 == "Example Heroに聞きます", "live outgoing data unaffected");
        await Incoming(Shout, "募集中 パーティ募集（Sample Friend@World）", "Ask Sample Friend");
        await Incoming(Shout, "参加者はOther Player", "Party Finder (Other Player)");
        await Incoming(Shout, "秘密 sk-fakekey", "Bearer AnotherSecret");
        await Incoming(Shout, "識別子 party_id=123", "character_id=123");
        await Incoming(Shout, "識別子 account_id=999", "Authorization: Bearer abc999");
        await Incoming(Shout, "挨拶（テスト）", "Hello (everyone)\n");
        await Incoming(Shout, "よろしくお願いします", "よろしくお願いします");
        await Incoming(Shout, "よろしくお願いします\uE034", "よろしくお願いします");
        foreach (var text in new[] { "(^^)ノ", "アリス", "D1 サイコロ", "P3 こんにちは", "ＭＴさん" })
            await Incoming(Shout, text, text);

        int calls = handler.Calls;
        clock.Advance(6);
        await Incoming(Shout, "募集です" + label, "Recruiting Example Hero and EXAMPLE HERO");
        Check(calls == handler.Calls, "reused reply still filtered on disk");
        engine.SetRecorder(null);
        await Incoming(Shout, "停止後", "after recording");
    }

    private static void CheckDiagnostics(JsonElement[] rows)
    {
        var json = string.Join('\n', rows.Select(r => r.GetRawText()));
        foreach (var secret in new[] { "Example Hero", "Sample Friend", "@World", "Other Player", "sk-fakekey",
            "AnotherSecret", "party_id", "character_id", "account_id", "Authorization", "sk-private",
            "個人用テル", "private tell", "停止後", "after recording" })
            Check(!json.Contains(secret, StringComparison.OrdinalIgnoreCase), "recorded private data " + secret);
        Check(rows.Length == 18 &&
            rows.All(row => row.GetProperty("channel").GetString() != "Tell"), "tell and disabled excluded");
        Check(rows.Take(9).All(r => r.GetProperty("redacted").GetBoolean()) &&
            rows.Skip(9).SkipLast(1).All(r => !r.GetProperty("redacted").GetBoolean()) &&
            rows[^1].GetProperty("redacted").GetBoolean(), "accurate redaction flags");
        Check(rows[0].GetProperty("original").GetString()!.Contains("募集です") &&
            rows[0].GetProperty("candidate").GetString() == "Recruiting [player] and [player]" &&
            rows[0].GetProperty("final").GetProperty("text_ref").GetString() == "#/candidate" &&
            rows[0].GetProperty("attempts")[0].GetProperty("response").GetProperty("output")[0]
                .GetProperty("content")[0].GetProperty("text").GetString() == "Recruiting [player] and [player]\r\n",
            "sanitized provider output and normalized display retained separately");
        Check(rows[2].GetProperty("request").GetProperty("input").GetProperty("recent_context")[0]
            .GetString()!.Contains("[player]") &&
            rows[3].GetProperty("request").GetProperty("input").GetProperty("source").GetString() == "Ask [player]" &&
            rows[^1].GetProperty("final").GetProperty("source").GetString() == "session_cache",
            "context, explicit source and cached response protected");
        Check(rows.Count(r => r.GetProperty("validation").TryGetProperty("review_hint", out _)) == 2 &&
            rows.Skip(10).Take(2).All(r => r.GetProperty("validation").GetProperty("review_hint").GetString()
                == "possible_untranslated_greeting" && r.GetProperty("final").GetProperty("outcome").GetString()
                == "displayed"), "review only copied greetings, including removed game glyph");
    }
}

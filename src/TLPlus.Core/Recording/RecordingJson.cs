using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace TLPlus.Core;

// Explicit projections only. Never serialize framework types, headers, exceptions or settings.
internal static partial class RecordingJson
{
    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static byte[] Header(string version, DateTimeOffset now) => JsonSerializer.SerializeToUtf8Bytes(new
    {
        type = "header", schema_version = 2, plugin_version = version, build = "review-fixes.2", created_utc = now,
        prompts = new { p1 = new { version = "translation-v1", instructions = OpenAiTranslator.Instructions } }
    }, Json);

    // Replace common secrets and direct contact/link data in every externally supplied string.
    // A timeout fails the record closed. Ordinary names in prose cannot reliably be recognized.
    [GeneratedRegex(@"(?i)\b(?:authorization|bearer|(?:api[_ -]?key|access[_ -]?token|refresh[_ -]?token|protectedkey|password|party[_ -]?id|content[_ -]?id|account[_ -]?id|character[_ -]?id|token)\s*[""']?\s*[:=]).*|(?:sk-|sess-|rk-)[a-z0-9_-]+|eyJ[\w-]+\.[\w-]+\.[\w-]+|(?:https?://|www\.|discord\.gg/)\S+|[0-9０-９]{12,}", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Sensitive();

    [GeneratedRegex(@"[\w.+-]+@[\w.-]+\.\w+", RegexOptions.NonBacktracking, 100)]
    private static partial Regex Email();

    // TextValue retains the visible PF label. The model can echo the name
    // without the link icon or label. Do not infer names from arbitrary prose.
    [GeneratedRegex(@"(?:Looking for Party|Party Finder|パーティー?募集|パーティー?ファインダー)[ 　]*[(（][ 　]*(?<player>[a-z][a-z'-]{1,19}[ 　]+[a-z][a-z'-]{1,19})(?<world>[ 　]*[@＠\ue000-\uf8ff][a-z]{1,32})?[ 　]*[)）]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex PartyFinderLabel();

    // Only high-confidence, event-local name cues. Bare prose is ambiguous.
    [GeneratedRegex(@"(?<![a-zA-Z'-])(?<player>[A-Z][a-zA-Z'-]{1,19}[ 　]+[A-Z][a-zA-Z'-]{1,19})(?:[ 　]*[@＠\ue000-\uf8ff][A-Za-z]{1,32}|(?=[ 　]*(?:さん|様|くん|ちゃん|[をにがはとでのもへ])))", RegexOptions.CultureInvariant, 100)]
    private static partial Regex TypedPlayer();

    private sealed class Filter
    {
        public bool Redacted;
        private HashSet<string>? players;

        // Collect first, including from late attempts, so earlier fields and
        // unlabelled echoes get the same treatment. Never retain across records.
        public Filter(TranslationTrace trace)
        {
            Scan(trace.Original);
            Scan(trace.Input.Text);
            Scan(trace.Input.ProtectedSource);
            foreach (var line in trace.Input.Context) Scan(line);
            Scan(trace.Candidate);
            Scan(trace.Display);
            for (int i = 0; i < trace.Input.Glossary.Count && i < 40; i++)
                if (((trace.Input.Selection?.PrivateHints ?? 0) & (1UL << i)) != 0)
                    Scan(trace.Input.Glossary[i]);
            foreach (var attempt in trace.Attempts)
            {
                if (attempt.Data.Response is not { } response) continue;
                foreach (var item in response.Output)
                foreach (var part in item.Content)
                {
                    Scan(part.Text);
                    Scan(part.Refusal);
                }
            }
        }

        private void Scan(string? text)
        {
            // Both name grammars require a space between the two parts. Most
            // messages contain neither a listing label nor a name cue.
            if (text == null || text.AsSpan().IndexOfAny(' ', '　') < 0) return;
            if (text.AsSpan().IndexOfAny('(', '（') >= 0) Collect(PartyFinderLabel().Matches(text));
            if (text.AsSpan().IndexOfAny("@＠さ様くちをにがはとでのもへ") >= 0 ||
                text.AsSpan().IndexOfAnyInRange('\ue000', '\uf8ff') >= 0)
                Collect(TypedPlayer().Matches(text));
        }

        private void Collect(MatchCollection matches)
        {
            foreach (Match match in matches)
            {
                players ??= new(StringComparer.OrdinalIgnoreCase);
                players.Add(match.Groups["player"].Value);
                // Bound replacement work on malicious or malformed output.
                // As with a regex timeout, the writer discards this record.
                if (players.Count > 16) throw new InvalidDataException();
            }
        }

        public string Hint(TranslationRequest input, int index)
        {
            if (((input.Selection?.PrivateHints ?? 0) & (1UL << index)) != 0)
            {
                Redacted = true;
                return "[user hint omitted]";
            }
            // A coincidental player match in a reply must not corrupt a shipped
            // mechanic name. Only the selected, public definitions qualify.
            var hint = input.Glossary[index];
            return Clean(hint, !ReferenceEquals(input.Selection?.Hints, input.Glossary))!;
        }

        public string? Clean(string? value) => Clean(value, true);

        private string? Clean(string? value, bool maskNames)
        {
            if (value == null) return null;
            var clean = Sensitive().Replace(value, "[redacted]");
            if (clean.Contains('@')) clean = Email().Replace(clean, "[redacted]");
            if (maskNames && players != null)
            {
                clean = PartyFinderLabel().Replace(clean, "Party Finder ([player])");
                clean = TypedPlayer().Replace(clean, "[player]");
                foreach (var player in players)
                    clean = clean.Replace(player, "[player]", StringComparison.OrdinalIgnoreCase);
            }
            Redacted |= value != clean;
            return clean;
        }
    }

    // Advisory only. Repeated names, role labels and kaomoji can be correct.
    // Detector includes decorated greetings. This never changes live output.
    private static string? ReviewHint(TranslationRequest input, string? candidate)
    {
        if (input.Direction != Direction.Incoming || input.SourceLanguage != "Japanese" ||
            !input.TargetLanguage.Equals("English", StringComparison.OrdinalIgnoreCase) ||
            candidate == null) return null;
        return JapaneseChat.IsRequestGreeting(input.Text) && JapaneseChat.IsRequestGreeting(candidate)
            ? "possible_untranslated_greeting" : null;
    }

    private static JsonElement Get(JsonElement node, string key) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(key, out var item) ? item : default;

    private static long? Number(JsonElement node, string key) =>
        Get(node, key) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt64(out long n) ? n : null;

    private static JsonElement[] Items(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Array) return [];
        return node.EnumerateArray().Take(64).ToArray();
    }

    // Only these provider fields can be retained, even in RAM. This projection runs on
    // the HTTP worker while the parser still owns its document. Filtering runs on the writer.
    internal sealed record Part(string? Type, string? Text, string? Refusal);
    internal sealed record Item(string? Type, string? Status, string? Role, Part[] Content);
    internal sealed record Projection(string? Model, string? Status, string? IncompleteReason,
        string? ErrorType, string? ErrorCode, Item[] Output, bool Truncated, object? Usage,
        string? Text, string? Path);

    public static Projection Project(JsonElement root)
    {
        static string? Read(JsonElement node, string key) => Get(node, key) is { ValueKind: JsonValueKind.String } value
            ? value.GetString() : null;

        var error = Get(root, "error");
        var usage = Get(root, "usage");
        var output = Get(root, "output");
        string? candidate = null, path = null;
        int parts = 0;
        bool truncated = output.ValueKind == JsonValueKind.Array && output.GetArrayLength() > 64;
        var messages = Items(output).Select((item, i) =>
        {
            var content = Get(item, "content");
            int remaining = 64 - parts;
            if (content.ValueKind == JsonValueKind.Array && content.GetArrayLength() > remaining) truncated = true;
            var projected = Items(content).Take(remaining).Select((part, j) =>
            {
                parts++;
                string? type = Read(part, "type");
                string? text = type == "output_text" ? Read(part, "text") : null;
                if (text != null)
                {
                    candidate = text;
                    path = $"/output/{i}/content/{j}/text";
                }
                return new Part(type, text, type == "refusal" ? Read(part, "refusal") : null);
            }).ToArray();
            return new Item(Read(item, "type"), Read(item, "status"), Read(item, "role"), projected);
        }).ToArray();
        return new(Read(root, "model"), Read(root, "status"), Read(Get(root, "incomplete_details"), "reason"),
            Read(error, "type"), Read(error, "code"), messages, truncated,
            usage.ValueKind == JsonValueKind.Object ? new
            {
                input_tokens = Number(usage, "input_tokens"), output_tokens = Number(usage, "output_tokens"),
                cached_tokens = Number(Get(usage, "input_tokens_details"), "cached_tokens"),
                reasoning_tokens = Number(Get(usage, "output_tokens_details"), "reasoning_tokens")
            } : null, candidate, path);
    }

    private static object? Response(Projection? response, Filter f) => response == null ? null : new
    {
        model = f.Clean(response.Model), status = f.Clean(response.Status),
        incomplete_reason = f.Clean(response.IncompleteReason),
        error = response.ErrorType == null && response.ErrorCode == null ? null : new
        {
            type = f.Clean(response.ErrorType), code = f.Clean(response.ErrorCode)
        },
        output = response.Output.Select(i => new
        {
            type = f.Clean(i.Type), status = f.Clean(i.Status), role = f.Clean(i.Role),
            content = i.Content.Select(p => new
            {
                type = f.Clean(p.Type), text = f.Clean(p.Text), refusal = f.Clean(p.Refusal)
            }).ToArray()
        }).ToArray(),
        truncated = response.Truncated, usage = response.Usage
    };

    public static byte[] Serialize(TranslationTrace t)
    {
        var f = new Filter(t);
        var input = t.Input;
        var last = t.Attempts.LastOrDefault()?.Data.Response;
        var original = f.Clean(t.Original ?? input.Text)!;
        bool sameSource = t.Original == null && input.ProtectedSource == null;
        var candidate = t.Candidate;
        var candidatePath = candidate != null && candidate == last?.Text
            ? $"#/attempts/{t.Attempts.Count - 1}/response{last.Path}" : null;
        var model = t.Attempts.FirstOrDefault(a => a.Data.Model != null)?.Data.Model;
        bool assignments = t.ValidationError == "Numbers or roles changed.";
        var display = t.Outcome == "displayed" ? f.Clean(t.Display) : null;
        var row = new
        {
            type = "translation", schema_version = 2, id = t.Id, session_id = t.Session,
            sequence = t.Sequence, timestamp_utc = t.Timestamp, channel = t.Channel.ToString(),
            direction = input.Direction.ToString(), source_language = f.Clean(input.SourceLanguage),
            target_language = f.Clean(input.TargetLanguage), original,
            request = model == null ? null : new
            {
                model = f.Clean(model), instructions_ref = "p1", store = false,
                max_output_tokens = OpenAiTranslator.OutputLimit,
                reasoning_effort = input.ReasoningEffort(model),
                input = new
                {
                    source_ref = sameSource ? "#/original" : null,
                    source = sameSource ? null : f.Clean(input.ApiSource),
                    recent_context = input.Context.TakeLast(6).Select(f.Clean).ToArray(),
                    omitted_context_count = t.Omitted, glossary = Enumerable.Range(0, Math.Min(40, input.Glossary.Count)).Select(i => f.Hint(input, i)).ToArray()
                }
            },
            attempts = t.Attempts.Select((a, index) => new
            {
                attempt = index + 1, started_utc = a.Started, http_status = a.Data.Http,
                api_ms = a.Data.ApiMs, response_bytes = a.Data.ResponseBytes, parser_result = a.Data.Parser, error = a.Failure,
                retry_after_ms = a.Data.RetryAfterMs, retry_scheduled = a.Retried,
                response = Response(a.Data.Response, f)
            }).ToArray(),
            retry_count = Math.Max(0, t.Attempts.Count - 1),
            timing_ms = new
            {
                queue = t.QueueMs, backoff = t.BackoffMs, ready = t.ReadyMs,
                api = t.Attempts.Sum(a => a.Data.ApiMs ?? 0),
                ordered_wait = t.ReadyMs.HasValue && t.Channel != ChatChannel.PartyFinder &&
                    input.Direction == Direction.Incoming ? t.TotalMs - t.ReadyMs : null,
                total = t.TotalMs
            },
            candidate = candidatePath == null ? f.Clean(candidate) : null,
            candidate_ref = candidatePath,
            display,
            validation = t.ValidationError == null && t.Candidate == null ? null : new
            {
                passed = t.ValidationError == null, reason = t.ValidationError,
                payment_check = input.ProtectedSource == null ? null : t.ValidationError switch
                {
                    null => "restored",
                    Payment.MarkerWarning => "markers",
                    Payment.TermsWarning => "terms",
                    "Numbers or roles changed." => "assignments",
                    _ => "unverified"
                },
                review_hint = ReviewHint(input, candidate),
                source_tokens = assignments ? RaidLanguage.Tokens(original).ToArray() : null,
                candidate_tokens = assignments ? RaidLanguage.Tokens(f.Clean(candidate) ?? "").ToArray() : null
            },
            final = new
            {
                dictionary_origin = t.Source == "local_dictionary" ? input.Selection?.LocalOrigin?.ToString() : null,
                source = t.Source, outcome = t.Outcome, reason = t.Reason,
                text_ref = display != null ? "#/display" : t.Outcome is "displayed" or "submitted" ? candidatePath ?? "#/candidate" : null,
                review_status = "unverified"
            },
            redacted = f.Redacted
        };
        return JsonSerializer.SerializeToUtf8Bytes(row, Json);
    }
}

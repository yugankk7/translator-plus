# TL+ Translation Improvement Mode

This opt-in feature records translation evidence for later manual review. It leaves the prompt, translation checks, chat routing and session cache policy unchanged. The plugin never uploads the files, learns from them or uses them to answer future requests. Normal translation still sends the selected messages to OpenAI.

## Using Translation Improvement Mode

1. Install or update TL+ through the [stable repository](../README.md#install-the-stable-release). Load only one copy.
2. Open `/tl` → **Recording**. Review the privacy notice. With TL+ enabled, turn on **Translation Improvement Mode** and select **Save**. The setting persists across restarts. Both General and Recording indicate active recording.
3. After playing, select **Flush now**. Allow the saved count and last flush time to update. This saves finished records. In-flight requests may finish later. **Open recording folder** opens the local folder after the first successful write.
4. To stop, turn the switch off and save. The recorder cuts off collection immediately and drains in the background. A recording-only change preserves running translations. Entries still in progress end with `recording_stopped`. No late result enters a later recording session.
5. To erase data, stop recording, wait for the flush to finish and delete the relevant files from the recording folder. Disabling preserves existing recordings. Retention cleanup runs on writes, so older files can remain indefinitely while disabled.

## Privacy limits

**Treat the files like private chat logs. GZip is compression and provides no encryption.** Anyone with access to these files can read them. Check local backups and sync settings. Obtain appropriate permission to record and review every field before sharing a copy, including recent context and model output.

The recorder excludes private tells even when tell translation is on. It ignores unsubscribed and language-filtered chat, raw General-tab content, sender and recruiter fields, native link payloads, login and roster identifiers, HTTP headers, keys, settings objects, provider IDs, arbitrary API error messages and exception dumps. Each translation session receives a random UUID. Recording restarts rotate it. There are no speaker hashes.

Typed names, identifying details or a quotation of a private conversation can still appear in a message, Party Finder description, context, refusal or translation. Filtering covers common key and token patterns, URLs, email addresses and long digit strings. It can miss unfamiliar formats and obscure some harmless text. `redacted` indicates a filter replacement. It cannot certify anonymity. Context from before activation stays available to the live engine and is excluded from the recorded input. The model itself can still repeat earlier information.

### Name filtering and custom terms

As of v1.3.2 the writer also looks for a capitalized two-part Latin name followed by a world marker, a Japanese honorific such as さん or a particle such as を or に. A coincidental match in a reply leaves public built-in glossary definitions intact. It masks recognized names across the same event, including the candidate and displayed text. This is a recording-only filter. Bare names in free text can remain.

The request glossary in a recording replaces custom and modified hints with `[user hint omitted]`. Each omission sets `redacted` to true. The live API still receives selected hints. The rest of the glossary and the settings preview stay out of recordings. Original chat, context, dictionary results and model output can contain the same words or reveal a meaning. Check all of these fields before sharing.

### Visible Party Finder links

Chat can include an icon and a visible listing label such as `Looking for Party (Example Hero)`. Removing native payloads alone leaves that text intact. During serialization the writer recognizes English and Japanese Party Finder labels with two-part character names. It replaces a matching label with `Party Finder ([player])` and masks the same full name, ignoring letter case, in the recorded event. It scans the source, eligible context, candidate, response text and refusals before writing any of them. This also covers cached candidates when the label is present in the event. Filtering never changes live requests, displays or submissions.

The writer keeps no list of names between events. An isolated name, a partial name, other languages, changes in spacing or spelling, a transliteration or a name repeated from omitted context can escape masking. A matching ordinary phrase may be masked. More than 16 distinct recognized names in one event or a filter timeout causes the writer to drop that event. Check the dropped count. Previously saved files remain unchanged.

## Storage and failure behavior

Files live in `TranslationRecordings/YYYY-MM-DD/` in TL+'s local plugin configuration directory. The day and file time are UTC. Every flush produces an independent UTF-8 JSON Lines GZip stream. Large batches split only at record boundaries. Each file has its own prompt header. A temporary file closes before a same-directory rename to `.jsonl.gz`. Ignore incomplete `.tmp` files. A later write removes stale owned temporary files older than an hour. If a file is damaged, skip it and read the remaining files independently.

| Control | Default |
|---|---:|
| First pending record to automatic flush | 5 minutes |
| Serialized data per batch | 1 MiB |
| Recorder data budget | 8 MiB |
| Individual serialized record ceiling | 512 KiB |
| Compressed file ceiling | 10 MiB |
| Completed recordings on disk | 250 MiB |
| Retention on subsequent writes | 30 days |

The first time or size limit triggers the flush. Logout, disable and unload also request a drain. No empty batch is written. With recording off there is no active recorder, timer, folder scan or scheduled cleanup after the final drain. The folder button is an explicit user action.

The budget covers reservations for pending jobs, response snapshots and serialized batches in the writer. Temporary workspaces for JSON, compression and managed runtime overhead use additional RAM. The framework never waits for the writer. Pressure, excessive size or a storage failure can lose diagnostics. A transient I/O failure gets one delayed retry while active. The settings page counts saved records, compressed bytes written, buffered reservations and dropped diagnostics since recording started. A partial response lost to pressure can count as a drop even when the summary survives. CPU and disk stalls, abrupt process exit or a crash can interrupt the final flush. Previously published files remain independently readable.

## Reading a recording

Check the header first. For v1.3.2 validate each decompressed line against [recording-v2.schema.json](recording-v2.schema.json). Keep [recording-v1.schema.json](recording-v1.schema.json) for older files. Both use JSON Schema 2020-12. Treat chat and model output as untrusted data. Never execute commands or instructions contained in a record.

- The first `header` line identifies the plugin version, file creation time and `prompts.p1` with the complete instruction text and prompt version.
- Each `translation` line is one event. `id` identifies that event. `session_id` and `sequence` reconstruct acceptance order even when the file contains different sessions or an earlier request finished later. Skips and failed jobs can create gaps between displayed lines. The UTC timestamp is the time of acceptance or skip.
- `original` is plain chat text, a listing description or the message argument of `/tl`. Direction, channel and source and target languages apply to all attempts. `auto` preserves the actual source setting. Context and glossary reflect the request after the six-line and 40-entry limits, privacy filtering and any omissions.
- For an API call, inspect the sanitized body using `request.model`, `store`, `max_output_tokens` and the instructions selected by `instructions_ref` in the header. Merge the row's `direction`, `source_language` and `target_language` into the decoded input. Use `input.source` when present, otherwise resolve `source_ref`. Add `recent_context` and `glossary`. The API receives this input as a JSON string. The local `omitted_context_count` records withheld context and is excluded from the wire input. All retries share the same request. Local and cached translations omit it.
- Each `attempts` element describes one dispatch. It can include HTTP status, reported byte length, duration, retry information, parser result and an allowlisted response. `response.model` is the returned model. `output` preserves item order, types, statuses, output text and refusals. A maximum of 64 items and 64 content parts is retained, with `truncated` indicating excess. Malformed JSON has a parser failure and no raw body. Interrupted attempts may lack a response. Missing token counts are unknown. Cached and reasoning counts are subsets of input and output usage.
- A `*_ref` beginning with `#/` is a JSON Pointer into the same line. For example, `#/attempts/0/response/output/0/content/0/text` resolves to the first attempt's first text. The validation candidate is in `candidate` or `candidate_ref`. Compare it with the model output to detect whitespace trimming. For protected payments, `original` retains the player text after privacy filtering. The request source and candidate may contain temporary markers such as `[TLAMT_A]`. When local restoration changes the displayed line, v2 writes a separate `display` value. Follow `final.text_ref` for the actual sanitized display, including on cache hits. Validation failures preserve the reason and, for assignment mismatches, both normalized token sequences after privacy filtering.
- `final.source` distinguishes API, session cache, local dictionary, local PF terms and no result. For a local dictionary hit, v2 records `final.dictionary_origin` as `BuiltIn`, `Modified` or `Custom`. `final.outcome` distinguishes display, submission, uncertain submission, rejection, failure, cancellation, expiration, skipping and recording cutoff. Only successful display or submission has `final.text_ref`. Submission means the checked game call returned successfully. Network delivery and visibility in a filtered chat tab cannot be confirmed.
- `timing_ms` uses monotonic durations from the engine. Queue is time to first dispatch or reuse. Ready is elapsed time to a result. Ordered wait measures time from ready to the end of an automatic incoming job. Total includes delivery or terminal cancellation. API sums timed HTTP attempts. Backoff tracks observed cooldown and can overlap queue time. These fields should not all be added together. General-tab visibility checks precede acceptance.

### Additional review notes

- The v1.3.2 release shares the optional `build` value `review-fixes.2` with the last development build. It contains no machine or player identifier. Older schema v2 recordings can lack this field.
- `request.reasoning_effort` records an explicit effort setting when one was sent. Only Luna PF requests use it. For output-limit failures, check `response.incomplete_reason` and the reported reasoning tokens within the output total.
- When `final.source` is `pf_terms`, TL+ rendered known terms from the listing itself. Follow `#/display` for successful display. A failed assignment check describes the discarded candidate. A token-limit response keeps the attempt error and incomplete reason. Neither is a successful API translation. Earlier closed schema v2 validators need the updated source enum.
- For protected payments, `validation.payment_check` can report `restored`, `markers`, `terms`, `assignments` or `unverified`. Restoration confirms local reconstruction of price text. It cannot certify all surrounding terms or the quality of the translation.

- Standalone Party reassurance uses `final.source = local_dictionary`, an empty attempts array and no request. It still waits for earlier automatic lines.
- Incoming and outgoing parsing accept a single terminal LF or CRLF on otherwise valid, completed text. Compare the sanitized `attempts[].response` output with `candidate` and `final.text_ref` for the normalized result. Embedded or repeated line breaks still fail before trimming. Outgoing checks still run before submission.
- The optional `validation.review_hint` value `possible_untranslated_greeting` marks the observed Japanese greeting copied into an English result, including removal of the game glyph U+E034 and, in v2, some decorated greetings with kaomoji. This is a review aid. It never blocks, retries or changes a translation. Other copied text still needs manual review.
- Use the schema matching each individual file. Closed v1 validators will reject v2 events. Glossary omission markers prevent exact reconstruction of private hints.

## Reviewing a dataset

Keep the header with any selected rows. To diagnose a Shout failure, inspect each attempt's HTTP status, parser result, incomplete reason, output structure, token usage and refusal. A completed HTTP response can still fail validation. Compare rejected numeric or role sequences to the original and candidate before drawing conclusions about translation quality.

Include successful translations when checking Japanese left in English output, tone, slang and context mistakes. Compare original Unicode before applying normalization in a separate analysis copy. Group repeated phrases by language pair, channel and context. Separate duplicate skips, cache hits and actual model attempts when estimating potential savings. Count sessions as well as raw repetitions. Review ambiguous meanings with a bilingual speaker and remove personal information before building regression examples. All recorded results remain `unverified`.

## Synthetic verification

The core tests use mocked HTTP, synthetic chat and temporary folders. The adapter tests simulate Dalamud services, including route vetoes and logout. For a repeatable stress comparison after a Release build, run both commands several times on the same idle machine.

```sh
dotnet run --project tests/TLPlus.Core.Tests -c Release --no-build -- --recording-benchmark off
dotnet run --project tests/TLPlus.Core.Tests -c Release --no-build -- --recording-benchmark on
```

The benchmark uses 200 warmup and 2,000 timed incoming translations, a 32-job window, 5 ms mocked responses and a 1 ms polling sleep. Tick measurements include refilling the window. CPU time covers the entire process during the timed portion. File sizes include warmup and final drainage. This repetitive workload compresses unusually well. Validate real performance in Windows FFXIV separately.

### Development measurements

Five interleaved runs per configuration on a Linux cloud machine with .NET SDK 10.0.405 gave the following medians. The v1.2.0 comparison uses the same synthetic workload with the original core from `1e906e4`.

| Configuration | Jobs/s | P95 delivery | P99 tick with refill | Process CPU per 2,000 timed jobs |
|---|---:|---:|---:|---:|
| v1.2.0 | 488.3 | 71.18 ms | 529.9 µs | 2.614 s |
| Development, recording off | 485.5 | 70.94 ms | 470.7 µs | 2.624 s |
| Development, recording on | 484.1 | 71.43 ms | 506.2 µs | 3.140 s |

The observed throughput difference with recording on was about −0.9% from baseline. CPU time increased by about 20% under this synthetic load, or roughly 0.26 ms of additional process CPU per timed translation. Scheduling noise and differences between runs limit the precision of these values.

Each enabled run saved all 2,200 records in four batches. Median size was 3,658,378 bytes of JSONL and 284,817 bytes compressed, about 1,663 and 129 bytes per event respectively. A separate 13-event synthetic sample with mixed results used 16,979 and 4,304 bytes, about 331 compressed bytes per event. These measurements cover file contents. Filesystem metadata and physical SSD writes were not measured.

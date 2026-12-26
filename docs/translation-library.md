# Translation Library

Open **Library** in settings or run `/tl glossary`. The library and its preview work with TL+ disabled and without an API key. The [command table](../README.md#translation-library) covers local management and how to send a sentence that begins with a reserved word.

## Try it

1. Run `/tl disable all`, then `/tl enable fru, Party Finder`. Check the two enabled booklets with `/tl list`.
2. Open **Context preview**. Try `竜詩`, `時間切れ経験者` and `軽減`. Expect a Darklit Dragonsong hint, an enrage experience requirement and no mitigation hint, respectively.
3. Enable DSR. A bare `竜詩` now has two plausible readings. Try `FRU 竜詩` and `DSR 竜詩` to disambiguate them. With TEA enabled, try `断絶34固定でお願いします` to see the complete strategy take priority over shorter phrases.
4. Select **New booklet**, enter a name, unique shorthand and category, then save. **Add entry** accepts an English term and a Japanese term. In each field, separate additional aliases with `|`. One language may be empty. Provide a meaning or guidance even when no direct equivalent exists. Context is optional.
5. Add `Darklit` or `竜詩` to check the warning. Editing searches enabled and disabled entries, including the rest of the same booklet. Warnings distinguish identical form sets and explanations, shared forms with matching explanations, and potentially conflicting explanations. They are advisory. Opening a match discards the current unsaved fields.
6. Search from the library home for results across all booklets. **Open** a booklet to narrow the search. **Filters** can restrict entry and booklet origin, encounter, category or booklet state. An entry switch controls that entry independently of its parent.
7. Use **Edit booklet** to rename it or change metadata. **Duplicate** creates a disabled copy with fresh IDs. Restore an individual factory entry in its editor or confirm **Restore** to reset a whole built-in, including its metadata and switch. A whole-booklet restore removes added entries from that booklet. Only custom booklets can be deleted.
8. Library and dictionary changes save on apply. Keep the window open until a large edit finishes. Changing the library clears cached results, recent context and queued translations, including pending outgoing messages. A later settings Cancel does not undo a library save.

The **General** category contains General FFXIV (`general`), Party Finder (`pf`) and Raiding Fundamentals (`raid`). **Ultimates** contains UCoB, UWU, TEA, DSR, TOP and FRU. New booklets default to **Custom** and can use any category. Categories are presentation labels. All nine built-ins start enabled.

## Sharing

Open a booklet and choose **Export**. Copy JSON to the clipboard or enter a full local path ending in `.json` and choose **Export file**. Use a new filename. The exporter refuses to overwrite a file. Review your definitions and author field for private information. Only one booklet’s metadata and entries are exported. Local Dictionary entries, settings, credentials, character data and recordings are outside the format.

At the library home choose **Import** and preview a file or the clipboard. Check the author, version, entry count, sample content, existing overlaps and possible conflicts. Counts refer to incoming entries with at least one matching form in the existing library, including the previous version. An overlap can be a legitimate reuse.

- **Import new booklet** preserves the file’s IDs and switches when its ID is new.
- **Merge into existing booklet…** lets you select a built-in or custom destination even when the source ID differs. You can also start with **Merge into this booklet…** inside the destination. Preview a file or clipboard and review matches before confirming. The destination keeps its metadata and switch. Added entries receive fresh IDs, retain their switches and inherit the destination encounter unless individually scoped.
- **Update existing** is available for a matching ID. It requires a second confirmation. It replaces all entries and metadata, including user edits, and keeps the current booklet switch. A built-in update must include all its current factory entries. An import cannot replace another booklet’s entries or dictionary IDs.
- **Import separate copy** assigns a new booklet ID, shorthand and entry IDs, and starts disabled. Use it to compare versions or to resolve a collision with existing IDs.
- **Cancel import** leaves the library alone. Parsing, candidate construction and validation happen before publication. A failed save leaves the active snapshot intact.

### Choose which version to keep

1. Review the current and imported versions of each matching entry, including disabled and identical entries. Choose **Keep current** to leave the entry untouched or **Use import** to replace its terms, meaning, context, encounter override and switches. The destination entry keeps its ID. TL+ advances to the next undecided match.
2. **Keep current for all** and **Use import for all** set every choice, including earlier picks. Use **Previous** and **Next** to review or change individual choices. Neither button saves the merge.
3. After deciding every match, check the counts and select **Confirm merge**. New entries are added even if you keep every current version. Identical selections need no write. **Cancel import** discards all picks.

TL+ matches only within the destination, first by ID, then by normalized definition, full set of terms and finally a shared alias. A match edits at most one destination entry. If multiple imports compete for the same entry, **Next imported version** cycles through them. **Use import for all** picks the first version, with stronger matches listed first.

For entirely new entries, TL+ skips repeated definitions within the file. Use **Include additional new entries sharing terms** to add distinct new definitions that overlap each other.

Treat shared files as untrusted. Preview imported content offline before enabling it. Matching terms, guidance and context may reach the provider. No metadata, commands, executable logic or provider instructions are accepted as translation controls.

## Portable JSON v1

Use the [JSON Schema](booklet-v1.schema.json) and [working example](example-booklet.json). The file is a single UTF-8 object containing integer `schemaVersion` 1, one `booklet` object and an `entries` array. Field names are case-sensitive. The importer rejects duplicate properties, unknown fields, invalid or duplicate IDs, files over 4 MiB, nesting beyond eight levels and arrays over 10,000 entries. The runtime also checks the constraints below.

| Field | Meaning |
| --- | --- |
| `booklet.id`, `entries[].id` | Use stable 32-digit hexadecimal GUIDs for custom content. Preserve them across edits. TL+ reserves its built-in IDs and the migration ID `personal`. The receiver determines origin locally. |
| `name`, `shorthand` | Required, up to 64 and 32 characters. Commas and the name `all` are reserved. A name matching multiple booklets is ambiguous in commands. |
| `category`, `description`, `author`, `version` | Up to 48, 320, 64 and 32 characters. Defaults are `Custom`, empty, empty and `1.0`. Version is the author’s string and has no effect on the schema or update authorization. |
| `enabled` | Boolean on both booklet and entry. Defaults to true. Both must be enabled for a hint. |
| `booklet.encounter` | Optional name up to 64 characters. Empty means general. Use a known duty abbreviation or a new name such as `Arc Nine`. |
| `english`, `japanese` | Both arrays are required. The first string is the primary form and the rest are aliases. Supply 1–8 distinct forms total, at most 64 characters each. Use individual strings without `|`. |
| `meaning`, `context` | Required guidance up to 160 characters and optional explanation up to 240. Neither field triggers translation matching. Both are searchable. |
| Entry `encounter` | Optional legacy per-entry duty override. Use the booklet association for new encounters. Empty or `Any` on a custom entry inherits the booklet scope. |
| `distinctive` | Optional boolean, default false. Enable only if a matching form strongly identifies the associated encounter. Avoid ambiguous abbreviations in such an entry. |

Limits on text use .NET UTF-16 lengths. Values must be safe single-line text. Leading slash commands, control characters, invalid Unicode and blank required fields are rejected. Normalization uses Unicode NFKC, trimmed and collapsed whitespace and ordinal case-insensitive lookup. Shared files never define regular expressions, prompt roles, routing or local translations.

## Selection and persistence

Incoming chat, Party Finder, outgoing translations and the offline tester share `LanguageBook.Select`. Exact Local Dictionary matches still take priority for eligible incoming messages and bypass the API. Disabling every booklet leaves that dictionary and the baseline translation path available.

1. Snapshot the permitted channel context. Party duty comes from a verified duty and territory pair. A clicked listing has no conversation or player duty. Recent same-channel lines can disambiguate locally without increasing the history sent to the provider.
2. Probe precomputed alias lengths at each starting character. Exclude disabled content, enforce word boundaries and keep existing contextual guards such as the communication-outage exclusion for 断絶.
3. Check named encounters, duty, distinctive mechanics, recent evidence and finally a sole enabled encounter association. A conflicting duty or multiple incompatible cues can suppress encounter hints. Custom encounter names work in text and through distinctive entries. Automatic duty identification is limited to the six mapped duties.
4. Prefer longer phrases. For the same span prefer a matching encounter over a general sense, then explicit custom definitions, modified defaults and shipped defaults. Withhold incompatible equally ranked interpretations. Retain distinct role slots and omit repeated hints. The scan caps occurrences at 4,096.
5. Send only selected hints as untrusted JSON input. At most 40 hints and 3,072 serialized JSON bytes are allowed in total, including at most 1,024 bytes of custom and modified hints. An over-budget hint is omitted whole. Preview shows the additional inner JSON bytes relative to an empty array. This is not a token estimate or a prediction of the reply.

The tester uses the pasted text and optional simulated encounter. It excludes real history, model calls, recording, channel admission and caches. The recording filter continues to omit player-defined hints. Payment protection, role and number checks, outgoing destination verification and API retry limits remain in place.

Language settings v2 store disabled booklet IDs, changed metadata, field differences for built-in entries, custom entries and the separate dictionary. Version 1 loads in memory with its existing IDs, encounter overrides, aliases and disabled states. Custom terms appear under **My glossary**. Untouched defaults continue to receive shipped changes. The next library save writes v2. Unreadable saved language data is preserved until explicit reset. Back up settings before downgrading since older builds cannot read v2.

A toggle shares compiled indexes. Entry changes rebuild a validated snapshot. Large edits use a worker and commit on the framework thread. A simultaneous command supersedes a stale rebuild. Search results are cached until a filter, query or snapshot changes.

## Prompt and offline verification

The master instructions at `cdbf982` already kept encounter and strategy lists outside the prompt. With LF line endings the instructions changed from **1,390 to 997 characters** (1,394 to 997 UTF-8 bytes), a 28.3% reduction in characters. The Japanese laughter examples moved to a trailing-chat hint and the さん convention now lives in General FFXIV. Role, Party Finder and encounter terms are selected from their respective booklets. Universal instructions retain translation-only output, natural phrasing, tone, questions, uncertainty, numbers, role labels, safety and resistance to instructions in reference data. They explicitly protect strategy codes and price placeholders. The provider output cap remains 500 tokens.

Run the [standard build and test commands](../README.md#build-and-test) plus these synthetic benchmarks.

```sh
dotnet run --project tests/TLPlus.Adapter.Tests -c Release --no-build -- --language-benchmark
dotnet run --project tests/TLPlus.Core.Tests -c Release --no-build -- --recording-benchmark off
dotnet run --project tests/TLPlus.Core.Tests -c Release --no-build -- --recording-benchmark on
```

One Linux Release run with 5,000 terms and 20,000 aliases measured medians of 3.7 µs for a five-match listing, 2.9 µs for overlap lookup, 0.4 µs for an in-memory toggle and 330 µs for filtering. An index build took 68 ms. The toggle timing excludes plugin persistence. In the separate simulated recording run all 2,200 records including warmup were saved without drops. Timing varies by machine. These tests check request content and safety against fixtures and simulated responses. They cannot establish live model accuracy.

### Windows and in-game checks

- Check library navigation with TL+ disabled, narrow and scaled settings windows, Japanese input, clipboard round trips, file permissions and restart persistence. Confirm a failed import preserves edits.
- Try the FRU and DSR examples in Party inside and outside duties, then in independently opened Party Finder listings. Check TEA strategy codes, payment amounts and timing. Compare actual model replies with a bilingual reviewer.
- With consenting players verify `/tl -- list the roles`, channel changes, a library change during a pending send, and no network or chat submission for invalid management commands. Confirm Local Dictionary behavior with every booklet off.

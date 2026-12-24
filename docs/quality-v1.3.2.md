# TL+ v1.3.2 translation guide

To update, refresh the [stable repository](../README.md#install-the-stable-release) in Dalamud and update TL+. Disable any development copy first. Existing settings carry over. The built-in glossary and dictionary work without any setup.

## Choose the right tool in Advanced

| If you want to… | Use… | Example |
|---|---|---|
| Explain a strategy, role, ability or abbreviation | Translation Glossary | In TEA, associate 断絶 with Wormhole Formation. |
| Translate a whole, repeated incoming line the same way each time | Local Dictionary | In Party, どまです！ becomes “No worries!” with no API request. |
| Translate a conversation or an ambiguous instruction | Normal translation | The model uses applicable terminology, tone and eligible recent context. |
| Check a change before saving | Test message | Pick Party Finder, choose TEA and paste a strategy list. |

**One glossary applies everywhere.** Party Finder, incoming chat and outgoing `/tl` share one set of terms across target languages. A definition is a hint. An English meaning never becomes a source term automatically. Enter recognized forms explicitly, e.g. `アムレン|アームズレングス|Arm's Length`. Review aliases before using them across languages. An ambiguous English word can produce an unwanted match.

**Privacy.** Matches, including the matched form, primary label and meaning, may be sent to OpenAI in the structured glossary field. Keep secrets, player names and private details out of definitions. A local dictionary hit makes zero API calls. The original chat line can still be eligible context for a later request. Translation Improvement Mode is optional and local. See the [recording guide](recordings.md) for its limits.

### Editing

1. In `/tl` → **Advanced**, select a tab. Search the source, aliases or meaning. Filter by encounter and origin. The dictionary also has a channel filter. On narrow windows, hover over a translation for scope and origin.
2. Use **Add** or **Edit**. Choose the encounter, or leave it at **Any**. Separate up to eight accepted forms with `|`. Use single-line text. Each glossary form can have up to 64 UTF-16 code units and its meaning up to 160. Each dictionary form can have up to 1,000 units, with up to 1,500 across the field. Translation length and safety checks still apply.
3. Dictionary entries specify Japanese → English or English → Japanese. **Any chat** excludes Party Finder. Select PF explicitly for a Japanese listing. A channel and encounter restriction both have to match. No deterministic translation runs on outgoing submissions. Legacy entries accept certain trailing punctuation. The food-buff pattern has editable singular and plural templates with a required `{n}` count from 1 to 9. The parser itself stays fixed.
4. **Apply to draft** validates the entry. A duplicate active form in the same scope and language pair is rejected. Disable a row using the table switch, restore an edited default or delete a custom row in its editor. **Restore built-ins** asks for confirmation and keeps custom rows on that tab. Resolve conflicts before restoring.
5. **Test message** uses the draft. It shows normalized source positions, selected matches, overlap and budget exclusions, final hints, protected tokens and any local result. Simulation assumes live channel and language admission. It uses no real history, game data, cache, recordings or network. The preview cannot predict a model response.
6. **Save** applies all pages immediately. Changes to the language data reset the session, including pending translations, history and cached values. **Cancel** discards the draft.

## How matches are resolved

- Normalize with Unicode NFKC. Preserve the original for the request and chat. Whole-message keys use ordinal equality after trimming outer whitespace. Exact entries outrank built-in punctuation fallback and the constrained food pattern. For equal dictionary keys, encounter plus channel wins, then encounter, then channel, then unrestricted chat.
- Glossary terms use case-insensitive ordinal comparison and ASCII word boundaries. Selected Japanese abbreviations have additional boundaries. The uppercase encounter abbreviation TEA is guarded separately. Only occurrences in the current text qualify.
- Resolve eligible overlaps by longer match, more specific encounter, custom before modified before built-in, then earlier source position. An exact same-scope collision fails validation. For example, `断絶34固定` wins over `34固定` and `固定` within that span. A separate occurrence of `固定` remains eligible. Distinct role slots are retained. Duplicate aliases of one concept produce one hint.
- The index probes only known term lengths for each starting character. Whole-message keys use a separate lookup. The scan caps collected occurrences at 4,096. Only 40 hints may be sent. Custom and modified hints together have a 1,024-byte budget as an escaped JSON array. Hints are kept whole. The model, six-line context ceiling, 500 output token ceiling and instructions remain unchanged.
- Keep four concurrent incoming calls, a queue of 32, ordered automatic display and separate outgoing priority. Local translations precede cache lookup and still pass validation, duplicate filtering and the same ordering checks. Validated model candidates are cached for up to 60 seconds by session, channel, direction, language pair, encounter, source and context. Recheck before use.

## Encounter context and intent

A matching duty row and current territory can identify TEA, FRU, DSR, TOP, UCoB or UWU for Party traffic. Unknown or conflicting evidence is handled conservatively. A clicked PF listing uses its own text alone. The association between the detail click and a separate listing duty ID has not been verified. A listing never inherits the player's current duty or recent chat. Custom terms cannot opt a short message into additional context.

A combination such as `1211 ヒラ先 停止 断絶` supports TEA terminology. P3 alone is insufficient. Avoid treating communication outages as Wormhole. In FRU, the combination `竜詩から 結晶まで` supports Darklit Dragonsong and Crystallize Time. A bare 竜詩 or a DSR title alone does not. A conflicting duty or multiple named encounters may suppress fight-specific hints.

Additional TEA evidence includes P3 with 時空潜航, P4 with 未来観測β, and a Jagd strategy with 1211 and ヒラ先. The glossary recognizes Inception Formation, Fate Calibration α and β, Almighty Judgment and the goal of reaching Wormhole in 断絶目指して. The Jagd hint includes the action to ignore the dolls. The guide forms りりど and リリド share the LilyDoll label. Guide hints supply no duty information.

Standalone incoming Japanese Party lines such as `どまですっ`, `D2できます`, `〆ておきますね` and `継続RCします` have editable local translations. `D2できますか？` still goes through normal translation. Specific Hallowed Ground and Holmgang notices preserve literal sound-cue text in the local display. They never submit commands or play sounds.

For incoming Party and PF in English, a recognized clock time is checked in position, including its minutes. `22時` can become `22:00`. Splitting `00:30` into two numbers or reversing recognized start and end cues fails validation. Outgoing validation remains strict.

Only manual Party Finder requests on the exact model ID `gpt-6-luna` use `reasoning.effort = low`. The selected model and 500-token ceiling stay in place. An incomplete response with reason `max_output_tokens` can use the local PF reading below. Other listings get a specific notice. TL+ never displays a partial response or retries a manual request. Check model compatibility and completion rates in game.

The glossary distinguishes ready-check ordering, attacking a shield, role coverage, Nisi apologies, guide names and assignment labels. Number and role checks catch many omissions and swaps, including adjacent labels. They cannot prove who covers whom when labels remain in order, verify the name of a guide, or decide whether a speaker is apologizing. An isolated greeting no longer draws in a previous introduction. A copied decorated greeting may receive an advisory recording flag. No new semantic retries are used.

### Recovery on completed and incomplete replies

- Completed replies can lose one terminal LF or CRLF before validation. A stray CR, second newline, embedded newline or other control still fails. Outgoing Japanese accepts the extra digit in `もう1回` or `あと1回` for an explicit “one more pull”, try, run or attempt with no other role or digit. The outgoing message still passes the command, byte length, Japanese script, assignment and destination checks.
- For incoming Japanese Party messages in English, a single `回目` or `発目` count from 1 to 9 can match an English ordinal with a compatible noun. A single adjacent role can move with a recognized “with” or hit assignment. A question about starting a phase can put its role before that same phase. Multiple assignments, times and payments keep their existing checks. A single omitted trailing sound cue can reappear as local text if the remaining numbers and roles agree.
- If the model exhausts its output budget or fails number and role checks, eligible English PF reads can show `[PF terms]` beside the original. This is a local reading of recognizable TEA terms or a clock deadline. It uses matching built-ins, preserves unknown wording and rechecks numbers, roles and clocks. User definitions never become literal instructions. The fallback excludes 万 payments and never reuses a partial reply, sends chat, retries or enters the session cache.
- If no safe reading is possible, the normal error remains. A later manual click can request a fresh translation. Session cancellation, duplicate suppression and the outgoing priority slot are unchanged.

## Japanese payment notation

Incoming Party and PF translations into English keep Japanese 万 amounts in the original notation, including full-width digits. The player sees `100万 on clear` for `クリア時100万` and `200万 per 1 food buff` for `1飯200万`. There is no automatic gil expansion. The original Japanese text remains available. Outgoing submissions keep the existing strict checks.

- For supported amounts, TL+ sends temporary markers in the API source and restores the original text locally. Immediate clear conditions and compact food or run rates travel with the amount. The original message identifies the cache entry, so listings with identical masked text and different prices remain separate.
- `1周当たり80万 保証30万` and `1周あたり80万 保証30万` both restore as `80万 per 1 run 30万 guaranteed`. `80万/飯 クリア時+30万` keeps the food rate and clear bonus separate. A conflicting bonus label on a guarantee is rejected. An isolated clause such as `初回のみ５０万` stays in Japanese.
- If a reply spells out a protected price, the reader also recognizes 萬, a “clear time” label before an explicit on-clear payment, a plus sign on an on-clear bonus and a slot separator such as `/D4`. Prices are restored from the original.
- Validate the marker count and order, other numeric instructions, roles and recognizable conditions. One identifiable price returned in place of a marker can be replaced entirely by the original. If a single self-contained rate, clear payment, guarantee or supported Japanese clause disappears, TL+ can append it in brackets when the remaining instructions agree and no competing price or terms appear. This uses no extra request.
- More than 12 amounts, conflicting conditions, damaged markers and ambiguous multiple offers can still prevent safe reconstruction. Explicit damage, item and real-currency quantities are excluded from masking. Dictionary translations still require matching values and terms. These checks cannot verify arbitrary agreements or identify every possible unit. Check the source before paying.

## Persistence and development checks

Stable IDs identify shipped definitions. The optional versioned LanguageData value in the existing Dalamud configuration stores sparse field overrides, disabled entries and custom rows. Unmodified fields inherit updated defaults. Old configurations use built-ins immediately. An invalid or unsupported payload falls back to defaults and is preserved until a confirmed reset and Save. The draft and preview are transient. The matcher reads an in-memory snapshot with no disk access. No sharing, sync, import/export or automatic learning is included.

If a custom entry or edited alias already occupies a newly shipped form in the same scope, the enabled player form takes precedence during load. The built-in keeps its other aliases or is disabled if none remain. Resolve the conflict in Advanced before restoring that default. Explicit duplicate edits still fail validation.

Run from the repository root with the pinned Dalamud dependencies available. All automated translations use synthetic fixtures and mocked services.

```sh
dotnet restore --locked-mode
dotnet build -c Release --no-restore -warnaserror
dotnet run --project tests/TLPlus.Core.Tests -c Release --no-build
python3 scripts/test_package.py
python3 scripts/package.py --testing
dotnet run --project tests/TLPlus.Adapter.Tests -c Release --no-build -- dist/repo.json
dotnet run --project tests/TLPlus.Adapter.Tests -c Release --no-build -- --language-benchmark
dotnet run --project tests/TLPlus.Core.Tests -c Release --no-build -- --recording-benchmark off
dotnet run --project tests/TLPlus.Core.Tests -c Release --no-build -- --recording-benchmark on
```

The testing script stages files locally. The glossary benchmark measures indexing, load and save of the language payload, filtering, allocation, CPU and normalized matching at 50 through 5,000 rows. Native rendering, storage latency in Dalamud and real model quality require a live test. Standalone RaidBench is deferred.

## Windows and gameplay checklist

- [ ] Back up settings, load only the development DLL, and check the version, access key, languages, model, channels and recording preference after a v1.3.1 upgrade. Test Windows key protection and a restart.
- [ ] At the smallest supported window size and typical UI scales, try all six pages, Japanese IME input, long meanings, scrolling and filters. Check contrast, hover details and responsiveness with a large glossary.
- [ ] Add a term and aliases, change a built-in, disable a default and try a duplicate. Preview before Save, Cancel, reopen, then save and reload. Test individual and confirmed bulk restore. Confirm a saved edit invalidates a cached result.
- [ ] Preview the same synthetic listing on each route with the same simulated encounter. Verify overlap explanations and no chat, billing, recording or history changes. For actual outgoing checks use a consenting test channel and confirm `/tl --where` first.
- [ ] Check Party duty entry and exit, a conflicting fight, a communication outage, FRU versus DSR, and rapidly switching between unrelated listings. Confirm right-click translates the clicked description once and sends nothing to chat.
- [ ] Compare payment text, conditions, rates and roles against the original. Confirm that `クリア時100万` shows `100万 on clear` with no converted price. Try full-width digits, multiple offers and a pair of listings differing only by price. Check for visible placeholder text. Review guide spellings, Nisi apologies, coverage direction and both ready-check orders with a bilingual player.
- [ ] Put a dictionary hit behind a slow incoming request. Verify ordering, duplicate suppression, cache invalidation, outgoing priority, cancellation on session changes and clean unload.
- [ ] With permission, use synthetic names and a private test glossary. Confirm recording starts only after opt-in, excludes tells, omits user hints, distinguishes dictionary origins and preserves payment candidate versus display. Flush, inspect locally, then disable. Check that no new records are created.
- [ ] Check the guide aliases after upgrading an edited configuration. Try a D2 offer and a D2 question in the preview. Verify a long PF listing on Luna and confirm ordinary requests still work on the other models.
- [ ] Before returning to stable, disable the development copy, restore the private configuration backup if needed and verify that only one copy handles commands.

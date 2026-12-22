# TL+ v1.3.1 development notes

This build targets incoming Japanese → English quality. The public release and feed are unchanged. Translation Improvement Mode remains optional. Use the [recording guide](recordings.md) before collecting another session.

## What changed

| Where | Behavior |
|---|---|
| Incoming Party | Reviewed standalone forms of どま, どまい, どまです, どんまい and ドンマイ resolve locally to “No worries”. Exclamations, lengthening, repetition and laughter have explicit variants. |
| Other channels and /tl | The new Party mappings do not apply. Earlier local phrases retain their existing scope. |
| Incoming English hints | アムレン and アームズレングス mean Arm’s Length. 絶アレキ names The Epic of Alexander (Ultimate). ナイサイ is Nisi. ヒラ and タンヒラ refer to healer and tank/healer roles. ヘタピT suggests a clumsy tank. In 手を攻撃 the hand is the target. |
| Encounter ambiguity | Wormhole Formation and Temporal Stasis hints require a matching current phrase and TEA evidence. Phase numbers alone are insufficient. Party Finder descriptions use only their own text. |
| Incoming parser | One terminal LF or CRLF can be removed before safety checks. Other line breaks and unsafe characters still fail. The outgoing parser is unchanged. |
| Diagnostics | Recognized visible Party Finder links and repeated full names are masked within a recording event. The copied greeting check adds an optional review hint. |

The whole-message list in `JapaneseChat.PartyReassurance` uses Unicode Form KC and outer whitespace trimming. It retains script distinctions and meaningful punctuation. Only add complete, reviewed variants. Include a similar-looking negative example and checks for other channels. The new lookup runs in the existing job. It cannot overtake an earlier line and never calls the API. The original remains eligible for context under normal rules.

`RaidLanguage.EnglishHints` runs after the existing context selection. It can use an explicit TEA reference or a narrow combination of encounter cues, such as P3 with 真心. A short message that receives no history can miss a mechanic. No additional history is requested. The glossary never substitutes words in live chat. The model can still omit a mechanic, misread agency, mistranslate a strategy name or invent tone.

## Validation boundaries

The translated output still needs the original ordered sequence of digits, percentages and role tokens. Expanding MT to “main tank”, ST to “off-tank” or 1飯 to “one food buff” can fail. The safety of any future exception depends on preserving slot identity, units, order and multiplicity. In particular, accepting an expanded role would not detect omitted Nisi. Keep numeric strategy codes, D1–D4 and H1–H2 literal. No new retries, broader rejection rules, persistent learning or cache changes are included.

An unchanged greeting is flagged for review only. Unchanged names, mixed messages, kaomoji and abbreviations can be appropriate. The optional hint is deliberately narrow. Recording flags cannot certify anonymity or language quality.

## Automated checks

Run the [Release tests](../README.md#build-and-test), Python packaging tests and [recording benchmark](recordings.md#synthetic-verification). `QualityTests.cs` exercises the dictionary, channel and language boundaries, ordering, stale cache precedence, contextual hints, parser and recorded results. The adapter suite includes a synthetic native Party Finder payload. All linguistic fixtures are synthetic or short generic phrases. HTTP doubles demonstrate deterministic behavior only. Keep gameplay files and other identifiable examples outside the repository.

## Recommended live gameplay checklist

- [ ] In Windows, disable all other TL+ copies. Extract every file from the development ZIP to a separate directory and register its `TLPlus.dll` under Dalamud Dev Plugin Locations. Confirm version 1.3.1 and the expected model, language, channel and recording settings. Check the saved key still works.
- [ ] With a consenting party, start with recording off. Try standalone どまです！, どま～, どまｗ and どんまい！. Confirm friendly local English, correct speaker and color, and no game submission. Repeat after enabling recording and saving.
- [ ] Check quotes, questions, negation, ドマ城 and a longer sentence. Confirm these use normal translation. Compare Say or CWLS and another target language without posting to a public channel.
- [ ] During a burst, check that a local phrase waits behind an earlier slow response. Check same-speaker duplicates and two different speakers. Verify four concurrent reads and separate outgoing priority with synthetic tests or recorded timing.
- [ ] Run `/tl --where` and check the compose destination. Only with a consenting group, verify a single explicit send and cancellation on a destination change. Check session isolation after a party or zone change.
- [ ] Review Arm’s Length timing, TEA, Nisi giver and receiver, hand as target and Wormhole in context with a bilingual player. Compare generic uses and unrelated contexts. Record missing or exchanged assignments separately from style issues.
- [ ] Right-click a Party Finder description and check that the result is local. With consent, inspect a visible listing link, echoed name, recent context and final text in a flushed recording. Check for the player placeholder, correct redaction flag and tell exclusion. Check that ordinary logs contain no chat text.
- [ ] Flush after outstanding work finishes. Check saved and dropped counts. Disable and save, allow the final drain, then verify no new recording activity. Inspect the files privately. GZip provides no encryption.
- [ ] For session two, compare unique strings and repeat-weighted events separately. Count local hits, cache hits, failures, copied greetings, ordered wait and tokens per completed call. Match model and channel mix where possible. Leave uncertain linguistic cases for review.

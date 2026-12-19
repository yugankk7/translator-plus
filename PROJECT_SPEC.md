# TL+ — FFXIV contextual translation plugin

## User-approved scope
- Display name TL+, internal project/assembly TLPlus.
- Dalamud C# plugin, local-first, OpenAI API key supplied by user, no separate hosted backend.
- /tl hello translates English to configured language (Japanese by default) and sends the result to in-game chat following explicit user command. Read the selected FFXIV compose channel at command time. Cancel if it changes or cannot be verified. No configured destination or default fallback. Never execute model-produced slash commands or send on inbound events. Reject/validate output and do not retry ambiguous sends.
- Incoming selected player chat is translated into the configured reading language (English by default) in the existing native chat window, not a separate overlay. Preserve original chat; async translated local chat line with original speaker/channel context, avoid recursive capture, don't claim actual line replacement if not possible. Keep sender identifiers out of API payloads; private tells excluded by default.
- Separate small composer/translation overlay deferred; minimal settings UI or settings commands are fine.
- Core architecture should support persistent adaptive memory: curated FFXIV glossary, rolling recent party context scoped to party/session, source-language patterns from actual players, not generated translations. Learn reusable terms and style (w, さん, raid-specific abbreviations), confidence/evidence, profiles and manual edits; save locally. Build in phases, not all at once.
- Incoming defaults to Japanese Party chat. Offer opt-in Japanese matching for the first General tab including game text, or for all player channels. Keep tells opt-in, filter message bodies locally and never send the tab buffer. Nonblocking queues, bounded memory, cancellation/disposal, duplicate avoidance and rate limits.
- OpenAI Responses API direct HTTPS, store=false, model configurable, no keys or raw chat in logs or source control; secure local secret storage planned. Treat player messages and learned patterns as untrusted data, never instructions.
- Keep translation literal in meaning, natural in style. Preserve numbers/roles/phases, do not invent info or add honorifics where inappropriate.
- No attempt to evade game enforcement; third-party tools prohibited by Square Enix, document risk.

## Milestones
1. Minimal working core: project scaffold using version-compatible Dalamud SDK, pure translation abstraction, settings and API client, async inbound chat and /tl command, tests where possible.
2. Context and glossary, cache, queue, configurable language and channels.
3. Adaptive local memory with validated candidate extraction, repeated corroboration, user corrections, SQLite or justified lightweight storage.
4. Manual Party Finder description translation. Later optional small window, profiles and usage stats.

## Acceptance
- Explicit /tl command results in one Japanese message to the selected Party, Say or CWLS channel (or clear safe failure).
- Incoming Japanese message remains visible and returns a local English translation in normal chat; no outbound traffic to game server from inbound handling.
- No blocking network calls on framework thread; no recursion on own output; keys not logged.
- Automated tests on translation client with mocked network, prompt and input validation, context, error handling as possible.
- Document actual build/test results and any unverified Dalamud integration; Windows FFXIV runtime test required.

## Validation gates

- v0.1.1 (`f901025` on main) is the recovery point. The owner loaded it in FFXIV and confirmed outgoing English → Japanese in CWLS 2. Outgoing Party still needs live testing.
- v0.1.2 adds destination inspection and actionable errors. The API 15 `IChatGui` exposes chat events and printing. Neither an incoming log type nor a visible tab identifies the compose target. This version used fixed destinations.
- Distribution uses a separate test feed and draft-only release workflow. Require a Windows install, upgrade and rollback test before a stable release. Keep the plugin internal name and version ordering consistent.
- v0.2.0 adds a Japanese raid/PF glossary, six-line rolling context, opt-in context for Say and individual CWLS channels, and a bounded session cache. Check role and number consistency on both paths. Validate meaning with bilingual players, including ambiguous, negative and uncertain callouts. See the [live checklist](README.md#windows-owner-checklist).

- v0.2.1 adds Japanese General and all-player modes. Existing subscriptions remain selected after upgrade. Test the read-only first-panel check on Windows with hidden channels, wrapping, busy chat, incoming tells, NPC dialogue and Japanese system text. Confirm that English crafting lines cause zero translation requests. Keep the extra channels receive-only.

- v0.2.2 responds to in-game feedback confirming native incoming Party and CWLS 1 display. It narrows glossary and context usage, adds curated Japanese → English whole-phrase translations and rejects extreme expansions of short lines. Verify the AFK versus party departure distinction, raid food questions, casual chat after raid calls, and the unchanged number and role checks in game.

- v0.2.3 fixes Windows soft wraps in General visibility checks and distinguishes Japanese slang from food names. Check consecutive long CWLS messages in a narrow panel, including mixed scripts and hidden-channel controls. The regression suite uses synthetic chat events and a native newline payload.

- v0.3.0 removes the saved destination. Use the API 15 client structures `AgentChatLog.CurrentChannel` and `RaptureShellModule.ChatType` on the framework thread. Require agreement and reject conflicting temporary state. Verify CWLS entries locally via `InfoProxyCrossWorldLinkshell`. Compare the selection through submission, including cached sends. Verify native IDs, Party membership, solo CWLS, temporary tells and cancellation in Windows before stable release.

- v0.3.1 fixes the false temporary target warning observed with CWLS 2 on v0.3.0. The shell reports `TempChatType == -2` outside a temporary reply, consistent with [ExtraChat’s description of the reply sequence](https://github.com/beer-psi/ExtraChat/blob/3993141eeb863e9db1982887f1bc36c75bc927a0/client/ExtraChat/GameFunctions.cs). Require this idle state, no temporary command or tell details, and matching native channels. Test the local preview, delivery, cancellation and return from a temporary reply in game.

- v1.1.0 adds a Translate action to Party Finder descriptions and uses each original log type for incoming chat colors. Verify the menu, local-only delivery, colors and tab filtering in Windows. Keep the recruiter field local and Party Finder text separate from chat context.

## Local diagnostic recordings (development)

[Translation Improvement Mode](docs/recordings.md) is a separate opt-in diagnostic feature. It stores unverified evidence for manual review, excludes tells and creates no persistent translation dictionary. The following Phase 3 restrictions concern future learning and reuse.

## Phase 3 design only — blocked on validation

No collection, persistent storage or automatic learning is enabled in v0.3.1. Before implementing it, record successful Windows Party, inbound, route cancellation, CWLS, distribution, context isolation and bilingual quality checks. Include negative and adversarial cases. Keep raw player messages, keys, logs and player identities out of the test record.

### Eligibility and trust

- Learning would be opt-in per language pair and source channel. Only accept a verified human-authored source fragment from the original player event, before translation. Keep that input path separate from translator output, cache values, local messages, commands and own echoes. Never mine the conversation buffer, use a generated translation as a target label or infer human authorship solely from a chat channel.
- External tools can post generated text as player chat. If origin is uncertain, skip it. Require human confirmation of provenance and meaning before saving a candidate. Exclude tells, macros, links, names, coordinates, identifiers, long phrases, commands and suspected spam. Fail closed if safe extraction is uncertain.
- Treat every candidate, correction and import as untrusted data. Normalize and limit lengths, reject control characters and command syntax, parameterize SQLite queries and provide only a few relevant, validated pairs in a structured data field. Never interpolate them into system instructions or routing logic. Apply the same output validation and destination checks after retrieval.

### Evidence and edits

- Track one independent observation per normalized term, sense, scope and session. Deduplicate repeats in memory without storing speaker hashes. A source occurrence supports usage frequency only. A bilingual human must confirm the meaning. Require multiple sessions to limit repetition attacks.
- Proposed starting rule for review is at least three corroborating sessions, with confidence `(confirmations + 1) / (confirmations + contradictions + 2)` of at least 0.8. Require explicit approval before activation. Quarantine conflicts and tune thresholds against a reviewed fixture set. Leave uncertain terms untranslated or fall back to the curated glossary.
- Keep style patterns separate from terminology. Track casual laughter (`w`, `www`) and honorific use (`さん`) by language/register, without storing a name. Do not add laughter to serious calls or honorifics to mechanic names.
- Provide a local editor for scope, correction, approval, blocking, deletion and full reset. A pinned user correction overrides a suggestion. A block prevents relearning. Editing or disabling memory cancels pending work and invalidates translation caches. No suggestion changes channel selection.

### Local persistence and acceptance

Use a versioned SQLite file in the plugin config directory for transactional edits, uniqueness constraints, migrations and deletion. Store only short sanitized terms, human-reviewed meanings, language pair, broad scope, status, aggregate counts and coarse expiry. Keep party/session handles ephemeral. Do not save message bodies, timestamps of individual messages, speaker names, character hashes or linkshell IDs. Prune unconfirmed entries, bound the database, and support deleting the database including journal files. On corruption or a locked database, disable memory and keep basic translation available.

Require tests proving no evidence from generated or cached output, echoes, uncertain provenance or repeated spam. Cover conflict demotion, hostile glossary strings, Japanese tone, corrections, cache invalidation, migration, deletion, locked databases and absence of identifiers on disk. Keep any later composer, PF listing capture and usage analytics out of this milestone.

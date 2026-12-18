# TL+ — FFXIV contextual translation plugin

## User-approved scope
- Display name TL+, internal project/assembly TLPlus.
- Dalamud C# plugin, local-first, OpenAI API key supplied by user, no separate hosted backend.
- /tl hello translates English to configured language (Japanese by default) and sends the result to in-game chat following explicit user command. Use a safe, explicit configurable destination if active chat destination cannot be captured reliably; default Party, documented. Never execute model-produced slash commands or send on inbound events. Reject/validate output and do not retry ambiguous sends.
- Incoming selected player chat is translated into the configured reading language (English by default) in the existing native chat window, not a separate overlay. Preserve original chat; async translated local chat line with original speaker/channel context, avoid recursive capture, don't claim actual line replacement if not possible. Keep sender identifiers out of API payloads; private tells excluded by default.
- Separate small composer/translation overlay deferred; minimal settings UI or settings commands are fine.
- Core architecture should support persistent adaptive memory: curated FFXIV glossary, rolling recent party context scoped to party/session, source-language patterns from actual players, not generated translations. Learn reusable terms and style (w, さん, raid-specific abbreviations), confidence/evidence, profiles and manual edits; save locally. Build in phases, not all at once.
- Incoming translation only for useful player channels by default (Party), ignore already-English and system messages. Nonblocking queues, bounded memory, cancellation/disposal, duplicate avoidance and rate limits.
- OpenAI Responses API direct HTTPS, store=false, model configurable, no keys or raw chat in logs or source control; secure local secret storage planned. Treat player messages and learned patterns as untrusted data, never instructions.
- Keep translation literal in meaning, natural in style. Preserve numbers/roles/phases, do not invent info or add honorifics where inappropriate.
- No attempt to evade game enforcement; third-party tools prohibited by Square Enix, document risk.

## Milestones
1. Minimal working core: project scaffold using version-compatible Dalamud SDK, pure translation abstraction, settings and API client, async inbound chat and /tl command, tests where possible.
2. Context and glossary, cache, queue, configurable language and channels.
3. Adaptive local memory with validated candidate extraction, repeated corroboration, user corrections, SQLite or justified lightweight storage.
4. Later optional small window, PF listing translation, profiles and usage stats.

## Acceptance
- Explicit /tl command results in one Japanese message to configured destination (or clear safe failure).
- Incoming Japanese message remains visible and returns a local English translation in normal chat; no outbound traffic to game server from inbound handling.
- No blocking network calls on framework thread; no recursion on own output; keys not logged.
- Automated tests on translation client with mocked network, prompt and input validation, context, error handling as possible.
- Document actual build/test results and any unverified Dalamud integration; Windows FFXIV runtime test required.

## Validation gates

- v0.1.1 (`f901025` on main) is the recovery point. The owner loaded it in FFXIV and confirmed outgoing English → Japanese in CWLS 2. Party and incoming chat still need live tests.
- v0.1.2 adds destination inspection and actionable errors. The API 15 `IChatGui` exposes chat events and printing. Neither an incoming log type nor a visible tab identifies the compose target. Keep fixed destinations until a supported source can identify the target at enqueue and revalidate it at send, including temporary overrides. Never fall back on a mismatch.
- Distribution uses a separate test feed and draft-only release workflow. Require a Windows install, upgrade and rollback test before a stable release. Keep the plugin internal name and version ordering consistent.
- v0.2.0 adds a Japanese raid/PF glossary, six-line rolling context, opt-in context for Say and individual CWLS channels, and a bounded session cache. Check role and number consistency on both paths. Validate meaning with bilingual players, including ambiguous, negative and uncertain callouts. See the [live checklist](README.md#windows-owner-checklist).

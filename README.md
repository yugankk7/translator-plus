# TL+

TL+ translates FFXIV chat through the OpenAI Responses API. It requires Dalamud API 15. Live translation requires a personal OpenAI API key. Library management and context preview work offline.

[Square Enix prohibits third-party tools](https://support.na.square-enix.com/faqarticle.php?id=5382&kid=68216). Using them risks account penalties. This project is unaffiliated with Square Enix. This plugin is distributed through a custom repository and has not been submitted to Dalamud's official repository.

[Download latest](https://github.com/yugankk7/translator-plus/releases/latest/download/latest.zip) · [Checksums](https://github.com/yugankk7/translator-plus/releases/latest/download/SHA256SUMS) · [In-game tests](#windows-owner-checklist)

## Install the stable release

1. Back up your TL+ settings privately. Remove the testing feed and disable any development copy before switching. Only load one copy.
2. In **Dalamud Settings → Experimental → Custom Plugin Repositories**, add and enable `https://github.com/yugankk7/translator-plus/releases/latest/download/repo.json`. Save and refresh the plugin installer.
3. Install **TL+**, open `/tl`, and check your settings. Use `/tl --where` to confirm the destination before sending a message.

For a development install, extract the entire ZIP into its own folder, unblock the downloaded archive first if needed and register the extracted `TLPlus.dll` under Dalamud's Dev Plugin Locations. Disable and remove any other TL+ copy before loading it.

## Usage

TL+ v1.5.1 has six Material settings pages. **General** manages OpenAI access and credit estimates, **Incoming** selects messages to read, **Outgoing** sets the writing language, **Recording** controls local diagnostics, **Appearance** previews accent colors and **Library** manages terminology. Library and dictionary edits save immediately when applied. **Save** and **Cancel** control the other preferences.

1. Open TL+ settings from Dalamud or type `/tl` with no message. TL+ starts disabled. Enter a personal OpenAI API key in the masked field, turn on **Enable TL+**, and save. Never put a key in chat.
2. **Incoming** defaults to Japanese Party chat, translated into English. The original stays visible. The local translation uses the original channel’s color and tab filters. Look for `[TL+]` next to the speaker’s name. Changing the Party color in FFXIV also changes how new Party translations appear. Say and each cross-world linkshell (CWLS) slot are opt-in. To read across channels, change **Read from** as described below. TL+ ignores its own messages and suppressed events.
3. **Outgoing** follows the channel beside FFXIV’s chat input. Select Party, Say or CWLS 1–8 in the game, check it with `/tl --where`, then enter `/tl hello`. TL+ translates and sends automatically. Japanese is the default target. **Say is public to nearby players.** Upgrading removes the destination dropdown and ignores your old saved destination. Your key, model, languages and incoming subscriptions are unchanged.
4. Choose a model from the **OpenAI model** dropdown and save. GPT-4.1 mini is the default. The list is built in, so availability depends on your OpenAI account. If you previously entered a model ID that isn't listed, **Keep saved model (unlisted)** preserves it until you save a different selection.
5. Settings also let you change the incoming source, reading and writing languages, replace the key or remove it and disable TL+. A conflicting `/tl` registration stays with its owner. Use Dalamud's settings button in that case.

### OpenAI credits

Open **/tl → General → OpenAI credits** and choose **View live balance in browser** to check [OpenAI billing](https://platform.openai.com/settings/organization/billing/overview). Select the organization for your API key. OpenAI does not provide the prepaid balance through the translation key.

For an in-game estimate, enter the current USD balance, for example `5.00`, and save. Check it in General or type `/tl --credits` for a local message. Enter a fresh amount after a top-up or other account activity. Leave the field blank to keep tracking. Replacing or removing the key clears the old estimate.

TL+ subtracts reported input, cached input and output token costs at built-in standard text rates for each API response, including retries that return usage. Cached translations and dictionary matches cost nothing. The estimate stops at zero and never blocks translation. Missing usage or unknown model rates flag an incomplete estimate. Prices can change, and discounts, unanswered requests, expired credits and use outside TL+ can make the estimate inaccurate. [OpenAI billing](https://platform.openai.com/settings/organization/billing/overview) is authoritative.

Only the remaining amount and incomplete flag are saved locally, periodically and on unload. Tracking works with recording off and makes no extra API requests.

### Translation Improvement Mode

**Off by default.** Open `/tl` → **Recording**, enable **Translation Improvement Mode** and select **Save**. The preference persists across restarts. The Recording and General pages show when recording is active. **Flush now** saves completed records in the background. **Open recording folder** works after the first successful flush.

This stores chat text, eligible context, translations, errors and timing on your computer. **Private tells are excluded. GZip provides no encryption.** Names and personal details may remain in text. Use only with appropriate permission and review the data before sharing. TL+ never uploads the recordings, uses them for automatic learning or imports them into the cache.

See the [recording guide](docs/recordings.md) and [v2 JSON Schema](docs/recording-v2.schema.json) for storage, deletion and analysis details.

### Translate a Party Finder listing

Open a listing, right-click its description and choose **Translate**. A local `[TL+][PF]` line shows the recruiter, original description and translation in your **Read in** language. Only you see it. You can do this while solo, regardless of the incoming channel and source language settings.

Opening the menu makes no network request. Clicking **Translate** sends the description to your configured OpenAI model unless a local dictionary entry or cached result applies. The recruiter field stays local. No recent chat is included, and listings never enter the context for chat translations.

### Read Japanese across channels

Open `/tl`, select **Incoming**, choose **Read from**, set **Read in** to English and save. Upgrading preserves existing subscriptions until you choose a broader mode.

| Read from | What qualifies |
| --- | --- |
| General tab (Japanese) | New Japanese messages matched to the first native chat panel, including player chat, NPC dialogue, system messages, crafting and battle text. |
| All player channels (Japanese) | Player messages even on channels hidden from General. Includes Party, CrossParty, Alliance, Say, Shout, Yell, Free Company, Novice Network, PvP Team, emotes, LS 1–8 and CWLS 1–8. Skips system and NPC lines. |
| Selected channels | Previous Party, Say and CWLS checkboxes with a choice of Japanese or English source. Default for new and upgraded installs. |

Both broader modes check the **message body** locally before queuing or calling OpenAI. `Quality increases by 951.`, `testtlplugin`, `www` and punctuation alone are skipped. `MT 軽減お願いします` qualifies and the complete mixed message is translated. Japanese in the sender field alone never triggers translation. No online language detection is used. Kana and kanji are recognized, including kanji-only callouts such as `散開`. Shared characters can also match Chinese. Romanized Japanese alone is skipped. This filter does not apply to explicit outgoing commands.

**Include private incoming tells** is off by default. Turn it on only if you want matching tell bodies sent to OpenAI. Outgoing tells, GM messages, Echo, debug messages and own chat echoes are excluded. The new channels do not supply rolling context and cannot be selected for outgoing messages.

General mode is experimental. The game does not attach a tab identifier to chat events. TL+ checks for an increase in matching lines on the first panel over the next 1.5 seconds. TL+ removes visual line wraps for this local comparison while preserving boundaries between posts. A matching event supplies the original body, even when it spans several rows. TL+ never uploads a panel snapshot. Scrolling back, hidden panels, formatting, repeated lines or a busy log can prevent a reliable match. Identical text can be ambiguous. If the panel is unavailable, General skips the event. Use **All player channels (Japanese)** if you want player chat independently of panel visibility. API costs can increase in busy areas or on a Japanese client.

### Check before sending

TL+ checks cross-world Party Finder groups before sending to Party. If the party is still forming, wait for the roster to load and use `/tl --where` before sending. The **Read from** option only affects incoming translations.

**v0.3.1 fixes the false “Temporary chat target (-2)” warning.** If v0.3.0 blocked a normal channel, update and run `/tl --where` again. Existing settings can stay as they are.

Use `/tl --where` for a local preview without an API request or game submission. The General, Battle and other log tabs control what you see. The selector beside the text input controls where you send. A preview does not lock the channel for a later command. Use `/tl -- <text>` to translate a message starting with a reserved word.

TL+ reads the native chat input and shell channel when you enter the command, checks them each framework update while waiting and checks again before sending. A detected change cancels the message, even if you switch back. Changing channels cannot recall a message already submitted or undo an API request already sent. If TL+ cannot verify the selection, it stops. Tells, temporary overrides and other unsupported targets have no fallback. Use the regular native channel selector when testing.

Failures show a local hint (key, access, model, quota, timeout, connectivity or output validation). Automatic incoming failures are limited to one notice per 30 seconds. For an uncertain game submission, check the destination before typing another command.

### Testing a CWLS

Select the intended linkshell in the FFXIV chat selector. For example, choose **CWLS 2** and confirm `/tl --where` reports **CWLS 2**. You can do this while solo. In Selected channels mode, check that slot under **Cross-world linkshells** if you also want incoming translations.

TL+ checks the slot’s name and membership locally and compares the name, founding time and membership status while the command is pending. FFXIV resolves the numbered slot at submission. Avoid reordering linkshells during a send. Recheck your slot after changing characters.

English source mode uses ASCII letters without Japanese script and can match other languages. For the Japanese writing target, a reply without Japanese script is rejected, including a response consisting only of role abbreviations.

## Translation Library

Open **Library → Translation Library** or type `/tl glossary`. The nine built-ins start enabled. Each has its own switch and entry count. To use only two, run `/tl disable all` followed by `/tl enable fru, Party Finder`. Library changes take effect immediately, clear the session cache and cancel pending translations. No plugin restart is needed.

| Command | Action |
| --- | --- |
| `/tl glossary` | Open the library in settings. |
| `/tl list` | Show names, shorthands, enabled states and entry counts locally. |
| `/tl enable fru`, `/tl enable fru, tea` | Enable one or more booklets. |
| `/tl disable uwu`, `/tl disable fru, tea` | Disable one or more booklets. |
| `/tl enable all`, `/tl disable all` | Toggle the whole library. |
| `/tl search 竜詩`, `/tl search darklit` | Show up to ten matches, including disabled booklets. |
| `/tl -- list the positions please` | Translate and send ordinary text beginning with a reserved word. |

Management commands are local, case-insensitive and available without a key. Use display names or shorthands. Unknown, ambiguous or missing names cancel the entire change. Use the explicit escape only when you intend to send a translation.

To add a shared file to a booklet, open the destination and choose **Merge into this booklet…**. Preview the JSON file or clipboard, review the additions and confirm. You can also choose **Merge into existing booklet…** from the **Import** preview. For each match, choose **Keep current** or **Use import**. **Keep current for all** and **Use import for all** set every choice at once. You can revise individual choices before confirming. New entries are added either way, and booklet settings stay intact.

**Context preview** shows which matched terms would reach the model, why others were excluded and whether the Local Dictionary would supply a result. Incoming chat, Party Finder and outgoing `/tl` use the same selection logic. Disabled booklets supply no hints. Keep personal information out of terms, meanings and context.

**Local Dictionary** is separate. A whole-message match such as `どまです！` (“No worries!”) skips both the API and translation cache, even with all booklets disabled. Its original text remains eligible for later same-channel context.

See the [editing, sharing and testing guide](docs/translation-library.md), [JSON Schema](docs/booklet-v1.schema.json) and [example housing booklet](docs/example-booklet.json).

## Raid translation

For Japanese → English, a small set of whole phrases has a built-in translation. For example, `離席します` means “I'll be AFK.” and `もう1飯いけますか？` means “Can we keep going for 1 more food buff?” Standalone `ぽんこつ` and `ポンコツ` use “Klutz” in player chat, while `とんかつ` uses “Tonkatsu (breaded pork cutlet)”. In a longer phrase, the meaning of `ポンコツ` can depend on whether it describes a person or a broken-down object. These whole-phrase matches need no translation request. Their original text remains eligible for later same-channel context. Questions about someone else, negations and longer messages still go through normal translation. These rules do not affect outgoing commands.

For incoming Party and Party Finder translations into English, TL+ keeps Japanese 万 prices as written. For example, `クリア時100万` displays as `100万 on clear`. TL+ restores the original amounts with their recognized rates, bonuses or guarantees and checks the surrounding roles and numbers. Some conditions stay in Japanese. Ambiguous or conflicting instructions can still be withheld. Read the original conditions before making a commitment.

For Party Finder with GPT-6 Luna, TL+ requests low reasoning effort to leave more of the 500-token budget for the translation. If the limit is reached, TL+ discards the partial result. There is no automatic retry.

An English PF read can show **[PF terms]** when a reply runs out of tokens or loses numbers or roles. TL+ reads recognizable TEA terms or a deadline from the original listing and leaves unfamiliar wording in Japanese. This is a partial local reading. Check the original, especially the strategy and filled slots. A later click can request a fresh translation.

A single line ending at the end of a completed model reply is removed before validation. Embedded line breaks remain blocked. Outgoing Japanese can express “one more pull” as `もう1回`. Incoming Party messages can use equivalent English ordinals and a limited set of single-role question and assignment forms.

TL+ suppresses unusually long expansions of short messages. TL+ checks the sequence of Arabic numbers, percentages and common role labels (MT, ST, H1, H2 and D1–D4) before displaying or sending. It accepts full-width equivalents. A mismatch produces a local error and suppresses the translation. This conservative check can reject valid rephrasing. It cannot verify the strategy, negation or meaning. Always check the original.

## Safety and privacy

- TL+ uses the [Responses API](https://developers.openai.com/api/docs/guides/migrate-to-responses) directly with `store=false`. API charges and [OpenAI data policies](https://developers.openai.com/api/docs/guides/your-data) apply. Requests include the message body, language settings and glossary. Party requests can include up to six previous eligible incoming Party lines from the last two minutes. The additional context checkbox is off by default. Enabling it applies the same limit separately to Say and each selected CWLS slot. Only incoming lines from the exact destination can supply context for an outgoing request. Sender fields, character IDs, party IDs and generated translations are excluded. Names or other personal details typed into a message remain part of its text.
- A session-only cache reuses validated translations for 60 seconds, up to 64 entries. A hit needs the same channel, direction, language pair, encounter, input and recent context. The model and glossary are fixed for that session. Cached text still passes the same checks. Only a fresh explicit command can send it. Context, duplicate records and cache entries expire in memory and are cleared on session reset. The optional recorder stores separate diagnostic files. No learning database is created.
- The local plugin configuration contains a Windows DPAPI-encrypted key scoped to the current user. Other software running as that user may be able to decrypt it. TL+ keeps keys, chat bodies and API responses out of ordinary Dalamud logs. The game and other plugins may keep chat logs.
- Party operation requires a complete roster of 2–8 distinct members including the local character. Regular parties also require a nonzero party ID. In a cross-world party or alliance, TL+ checks the local subgroup in the game’s cross-world roster because the regular list can be empty. Party and CrossParty messages with unverifiable party state are skipped. Character, world, zone, instance, party ID, subgroup, roster or translation settings changes cancel pending work and clear context. Party identity is checked again immediately before submission.
- Up to four incoming requests run concurrently per session. The framework fills available slots on each update. Up to 32 additional chat lines can wait. A manual Party Finder request gets the next incoming slot. One explicit `/tl` can run independently even when all four are busy. A second pending command gives a local error.
- Incoming chat appears in acceptance order, including local phrases and cache hits. A slow request can delay later lines on screen. Failed, cancelled and expired lines release their positions. The duplicate window is five seconds, the HTTP timeout is 15 seconds and each job expires 30 seconds after acceptance. Excess incoming lines are skipped.
- HTTP 429 pauses new API requests for the session. TL+ honors `Retry-After` in seconds or as an HTTP date. The fallback delay doubles from one second up to eight seconds. Automatic chat gets at most one retry within its original lifetime. A wait longer than the remaining lifetime fails the job immediately. Manual requests and game submissions are never retried.
- Only the explicit command path can submit to the game. TL+ builds a fixed `/party`, `/say` or numbered `/cwlinkshell1` through `/cwlinkshell8` prefix and calls the checked [ECommons chat method](https://github.com/NightmareXIV/ECommons/blob/8669f3d44c113c54b0fa1e22f9338be6ad634c01/ECommons/Automation/Chat.cs). TL+ rejects leading commands, control and formatting characters, angle brackets and messages over 450 UTF-8 bytes. Submission is attempted once. If delivery is uncertain, check chat before issuing another command. Translations can be wrong.

## Build and test

Use the .NET 10 SDK and the [Dalamud API 15](https://dalamud.dev/versions/v15/) assemblies. On Windows, the SDK looks in `%APPDATA%\XIVLauncher\addon\Hooks\dev`. For another location, set `DALAMUD_HOME` to the directory containing `Dalamud.dll`. For a build machine, extract the [official distribution](https://goatcorp.github.io/dalamud-distrib/latest.zip) outside the repository and verify the API level first. That link tracks the current release.

From the repository root, run the executable test suites with the following commands.

```sh
dotnet restore --locked-mode
dotnet build -c Release --no-restore -warnaserror
dotnet run --project tests/TLPlus.Core.Tests -c Release --no-build
dotnet run --project tests/TLPlus.Adapter.Tests -c Release --no-build
```

The core suite can also run independently without Dalamud via `dotnet run --project tests/TLPlus.Core.Tests`. The plugin build produces `src/TLPlus/bin/Release/TLPlus.dll` and a development archive at `src/TLPlus/bin/Release/TLPlus/latest.zip`. Keep the accompanying DLLs and manifest together.

### Verification checkpoint

The owner verified v0.1.1 loading and outgoing English → Japanese in CWLS 2. Subsequent in-game tests confirmed incoming native translations in Party and CWLS 1. They also exposed an AFK mistranslation, invented tactics in casual chat and a rejected food-duration question. A simulated General panel reproduced the missing long lines with Windows line breaks. Both test messages reached the mock translator intact after the v0.2.3 fix. The owner confirmed that live Windows checks for chat routing, cancellation, installation, upgrade and rollback passed before the v1.0.0 release.

A Linux x64 Release build with .NET SDK 10.0.405, Dalamud.NET.Sdk 15.0.0 and Dalamud 15.0.4.3 passed with zero warnings and errors. Both suites and the ZIP integrity checks passed. Tests use mocked HTTP, simulated game services and a captured send delegate. They cover upgrades, all eight CWLS mappings, unknown and conflicting selections, switches during a pending request, slot changes, late results and cached sends. Automated tests do not submit messages to the game. The DPAPI round-trip test runs only on Windows.

### Windows owner checklist

Before release, verify the [Translation Library checklist](docs/translation-library.md#windows-and-in-game-checks), the [v1.3.2 regression checklist](docs/quality-v1.3.2.md#windows-and-gameplay-checklist) and the following in Windows FFXIV with a compatible Dalamud build and a consenting test party.

- [ ] While solo, right-click a Party Finder description. Confirm Copy still works and Translate shows the original and translation once, even if you close the listing. Check that no chat message goes to another player.
- [ ] Give Party and two CWLS slots different chat colors. Confirm each translation matches the original color, appears on the same tabs and plays no second notification. Change one color and check again.
- [ ] Select General tab (Japanese) and narrow the chat window. Have another CWLS member post two different long Japanese lines, one with mixed English. Each should wrap onto several rows and produce exactly one local translation. Hide the channel from General and confirm new messages there are skipped.
- [ ] With English selected for reading, compare `離席します` (AFK), `離席しますか？` (question) and `PTを抜けます` (leaving the party). Try `もう1飯いけますか？` after raid chat. Confirm it retains 1, asks about extending the session and has no number error.
- [ ] In General mode, ask a friend to send `軽減お願いします` and `MT よろしく` in FC or LS chat. Confirm a single local translation for each. Hide that channel from General and send a different Japanese message. Check that it is skipped, then repeat with All player channels and confirm it translates.
- [ ] Check English crafting spam, punctuation, a Japanese NPC line, wrapped text, switching tabs and tells with the private option off and on. Confirm the outgoing destination stays unchanged.
- [ ] Run both test suites on Windows. Load the development DLL in Dalamud, open settings, save a key, reload, and verify that the encrypted key works. Verify removal and disabling.
- [ ] Have another party member send Japanese text. Confirm the original remains, a single local translation appears with the correct name and channel, and the other player receives nothing from TL+. Check English, own echoes, duplicate messages and tells.
- [ ] Select CWLS 2 and run `/tl --where`. Expect `[TL+] /tl → CWLS 2` with no API request. Only if it matches, try `/tl hello` with a consenting group and check that exactly one message arrives there. Test again after leaving a temporary tell.
- [ ] Upgrade with a saved CWLS destination. Check that the destination dropdown is gone and your other settings remain. Use `/tl --where` in Party, Say and two CWLS slots. Compare the local reply with the channel beside the chat input. Stop if they disagree. Confirm a tell, a temporary reply, an unsupported channel and `/tl --wher` cannot send.
- [ ] Before entering a duty with a cross-world Party Finder group, select Party and run `/tl --where`. Expect `[TL+] /tl → Party`. Confirm one message with a consenting group. Check that leaving the group during translation cancels the send. Repeat the preview inside the duty.
- [ ] Select Party with a consenting group and enter `/tl hello`. Confirm a single Japanese message reaches Party with no echo translation. Select CWLS in FFXIV and repeat without reopening settings.
- [ ] Switch between two consenting channels while a fresh translation is pending. Expect a cancellation and no delivery to either channel. Switch back and verify no delayed send. Try a second command during translation and check that it cannot replace the first target.
- [ ] While solo, select a consenting test CWLS for both directions. Check that `/tl hello` reaches that slot once. Ask another member to send Japanese text and verify that only you see the appended translation. Confirm unselected slots stay untranslated.
- [ ] Change party or settings while a request is in flight. Verify cancellation, no stale delivery and no context carried forward. Also test an invalid key, a missing party, logout and plugin unload.
- [ ] In a consenting group, try `D1は2番の塔かも`, `次は頭割りじゃなくて散開です` and `リプお願いできますか？`. Check for D1, tower 2, uncertainty, spread instead of stack, and a request for Reprisal. Test `/tl H1 and H2 might need mitigation at 50%` and verify roles, percent and uncertainty.
- [ ] Test Party and two CWLS slots with different assignments and short follow-ups. Confirm independent context with the additional option on and off. Repeat after changing party and after two minutes. Check that a translation never triggers another send.
- [ ] Test a repository installation, v0.3.0 → v0.3.1 upgrade, reload and rollback. Confirm exactly one TL+ entry and one `/tl` handler.

See [PROJECT_SPEC.md](PROJECT_SPEC.md) for the roadmap and the validation gate for persistent learning.

## Custom repository testing

The separate testing feed contains experimental builds. Check the source and install only if you trust its maintainer. A custom repository can deliver executable updates.

1. Back up your local TLPlus configuration privately. Disable and unload the development copy, remove its DLL or folder from **Dalamud Settings → Experimental → Dev Plugin Locations**, and restart if it remains loaded. Keep the old files outside watched directories. Never run two copies.
2. Under **Experimental → Custom Plugin Repositories**, add and enable `https://raw.githubusercontent.com/yugankk7/translator-plus/tlplus-testing/repo.json`, then save. Refresh the plugin installer, search for **TL+**, confirm the source and version, and install.
3. Open `/tl`, verify key status and incoming subscriptions, then select your FFXIV chat channel and check `/tl --where`. Re-enter the key in settings if needed. Test only with consenting players.
4. For an update test, install the earlier build while the feed advertises it or use the local rehearsal below. Refresh and update through the installer. Check the new version, saved settings and a single command registration. To roll back, disable and uninstall the repository copy, remove the testing feed, then restore the old dev path and config.

### Building and rehearsing a feed

After a Release build, run `python scripts/test_package.py` and `python scripts/package.py --testing` with Python 3.10+. This stages `dist/latest.zip`, `dist/repo.json` and checksums. The generator validates the SDK package against its runtime dependencies, API and version. The test feed refers to versioned ZIPs on the separate `tlplus-testing` branch. Stage all three files under `vX.Y.Z/` and copy the new manifest to the branch root in one commit. Keep old packages for cached manifests. Never replace a ZIP for an existing version.

To rehearse an upgrade on Windows, download the versioned manifests from the testing branch (`v0.3.0/repo.json`, then `v0.3.1/repo.json`). Serve a folder containing only the first manifest as `repo.json` with `python -m http.server 8765 --bind 127.0.0.1`. If your Dalamud build allows local HTTP, use `http://127.0.0.1:8765/repo.json` as the only TL+ feed. Install, replace the file with the newer manifest and refresh. The packages still download from GitHub. Remove the temporary feed and stop the server afterwards.

### Stable releases

GitHub Actions builds and tests on Windows with a hash-checked API 15 distribution. Branch and PR runs upload artifacts only. After live validation, a maintainer can push a matching `vX.Y.Z` tag to create a **draft** with the production manifest, package and checksums. Review before manually publishing as the latest stable release. Only then use `https://github.com/yugankk7/translator-plus/releases/latest/download/repo.json`. Each manifest points to its exact version's ZIP. Remove the test repository before switching. No hosted translation service is involved.

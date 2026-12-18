# TL+ experimental packages

This branch is a testing feed for Dalamud API 15. No stable release has been published here.

**Active channel testing in v0.3.1** — `/tl` follows the channel selected beside the FFXIV chat input. Your saved destination is ignored. Check with `/tl --where` before sending. Party, Say (public) and CWLS 1–8 are supported. Changing channels while waiting cancels the send. Native selection still needs in-game verification.

Use only one TL+ copy at a time. Disable the development DLL before adding this URL in Dalamud's Custom Plugin Repositories.

```text
https://raw.githubusercontent.com/yugankk7/translator-plus/tlplus-testing/repo.json
```

| Test version | Download | Verification | Source |
| --- | --- | --- | --- |
| v0.3.1 | [Fix the false temporary target (-2) warning](https://raw.githubusercontent.com/yugankk7/translator-plus/tlplus-testing/v0.3.1/latest.zip) | [SHA-256](v0.3.1/SHA256SUMS) | [27ab450](https://github.com/yugankk7/translator-plus/tree/27ab4506840e52d436ccb90753b2abba35502850) |
| v0.3.0 | [Follow the native chat selector](https://raw.githubusercontent.com/yugankk7/translator-plus/tlplus-testing/v0.3.0/latest.zip) | [SHA-256](v0.3.0/SHA256SUMS) | [c3172f5](https://github.com/yugankk7/translator-plus/tree/c3172f50a083090f83f365a374f15cd988ac0078) |
| v0.2.3 | [Wrapped General chat on Windows and kana slang](https://raw.githubusercontent.com/yugankk7/translator-plus/tlplus-testing/v0.2.3/latest.zip) | [SHA-256](v0.2.3/SHA256SUMS) | [1d59199](https://github.com/yugankk7/translator-plus/tree/1d59199fc0c3f17fa8c639381979be0b3b30756a) |
| v0.2.2 | [AFK, food buff duration and selective glossary](https://raw.githubusercontent.com/yugankk7/translator-plus/tlplus-testing/v0.2.2/latest.zip) | [SHA-256](v0.2.2/SHA256SUMS) | [789759e](https://github.com/yugankk7/translator-plus/tree/789759ecc06b69287add3ad9be7254f85ae9de0d) |
| v0.2.1 | [Japanese in General and all player channels](https://raw.githubusercontent.com/yugankk7/translator-plus/tlplus-testing/v0.2.1/latest.zip) | [SHA-256](v0.2.1/SHA256SUMS) | [60b39c3](https://github.com/yugankk7/translator-plus/tree/60b39c30da0a4331e301649e99626e8db827f140) |
| v0.2.0 | [Context and raid terminology](https://raw.githubusercontent.com/yugankk7/translator-plus/tlplus-testing/v0.2.0/latest.zip) | [SHA-256](v0.2.0/SHA256SUMS) | [7e1efa2](https://github.com/yugankk7/translator-plus/tree/7e1efa26e162c8c2afe6c181e00dd3642e41b418) |
| v0.1.2 | [Routing and errors](https://raw.githubusercontent.com/yugankk7/translator-plus/tlplus-testing/v0.1.2/latest.zip) | [SHA-256](v0.1.2/SHA256SUMS) | [74f3d9d](https://github.com/yugankk7/translator-plus/tree/74f3d9d6df467bf740dd065c309a6e01229f983d) |

Packages are Release builds from Linux x64 targeting Windows. Each ZIP contains the plugin, manifest and runtime dependencies. See the [installation and update guide](https://github.com/yugankk7/translator-plus/blob/dev/v0.2.0-testing/README.md#custom-repository-testing) and [in-game checklist](https://github.com/yugankk7/translator-plus/blob/dev/v0.2.0-testing/README.md#windows-owner-checklist).

Square Enix prohibits third-party tools. TL+ sends selected chat and context directly to OpenAI with your key. Charges and data policies apply. Verify the intended channel with `/tl --where` and check your character's CWLS slot before sending.

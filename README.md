# TL+

Work-in-progress C# translation core and executable smoke test project for a Dalamud plugin. Not an installable plugin yet.

**Design:** /tl hello will translate and send after explicit user submission. Incoming Japanese player chat should remain visible with an English translation in the native chat window. No separate translation window in v1. The game adapter and learning store are not implemented.

## Current checkpoint
- OpenAI Responses API client, configurable model and target languages, store=false.
- FFXIV baseline glossary, contextual request input, JP script heuristic, separate inbound local display and explicit outbound contracts, basic output constraints.
- Mocked API and chat port smoke tests drafted.
- No live API calls, no account secrets, no hosted server.
- .NET 10 SDK is missing in the current environment; source and tests have not been compiled or executed.

Run the standalone tests in a .NET 10 environment:
```sh
dotnet run --project tests/TLPlus.Core.Tests
```

## Next Codex task
Read PROJECT_SPEC.md. Finish the Dalamud adapter using the installed supported API level (API 15 docs currently indicate SDK 15.0.0; verify installed release).
1. Build against actual Dalamud references, register /tl, subscribe to IChatGui.ChatMessage, use documented IChatMessage.LogKind, Message and Sender, filter eligible third-party player lines and generated echoes. Copy values before returning from callback. Preserve original, use local chat Print on framework thread; note native chat may append later rather than retroactively updating a line.
2. Safe explicit outgoing send through a version-compatible adapter. Verify destination/party-session identity before submission and abort if changed. Capture current channel if reliably supported; otherwise explicit configurable Party default. Do not use IChatGui.Print as network send. Ensure command collision handling and one send only. Do not ship unverified native interop.
3. Bounded async workers with cancellation, rate limits and context lifecycle; no raw chat logging. Add minimal settings for API key (secure local storage), model, channels, source/target and enable/disable.
4. Build and test core and adapter, then real game integration tests on Windows by owner. Only after v1 implement validated persistent learning store. Do not add an overlay in this milestone.

## References
- https://dalamud.dev/versions/v15/
- https://dalamud.dev/api/Dalamud.Plugin.Services/Interfaces/IChatGui/
- https://dalamud.dev/api/Dalamud.Plugin.Services/Interfaces/IFramework/
- https://developers.openai.com/api/docs/guides/migrate-to-responses
- https://developers.openai.com/api/docs/guides/your-data
- https://support.na.square-enix.com/faqarticle.php?id=5382&kid=68216

Square Enix prohibits third-party tools. This project is not affiliated with or approved by Square Enix. Dalamud also has an AI-use policy for official repository submissions; this AI-assisted prototype is not being submitted there.

# Windows UI languages

The app selects labels using the process UI language on startup. The [locale resolver](../src/Nuvio.Domain/Localization/UiLocale.cs) maps language, script and region to 30 resource sets. Traditional Chinese is selected for `zh-Hant`, Taiwan, Hong Kong and Macao. An explicit script takes precedence over the region. Brazil uses `pt-BR` and other Portuguese regions use `pt`. An unavailable translation falls back to the existing English wording.

The [pinned Compose resources](https://github.com/yilmazcabuk/nuvio-desktop/tree/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/composeResources) supply 203 control and format keys plus two plural keys for current WinUI screens. Each neutral [resource entry](../src/Nuvio.Application/Localization/Labels.resx) records its original Kotlin key. The C# identifier uses PascalCase. Plural quantities share a base key with a quantity suffix. Missing quantity forms use the language’s `other` form first. Missing plural families use English quantity rules. The formatter supports positional or sequential integer and string placeholders, escaped percent signs and literal argument values.

The translated controls include sign-in, profile selection, player menus, chapter counts, audio and subtitle settings, Home navigation, episode badges and downloads. Provider data, filenames and titles retain their original spelling. The Windows-specific controls without matching source text remain in English. Some languages have fewer translations than others. The shell and profile dialogs follow the resolved locale’s reading direction. Artwork, video, seek direction, email addresses and transport order retain their original orientation. Live language switching is outside this pass.

The Stage 6 pass added the optional remembered-profile setting, release channel controls and matching labels in sixteen views. The neutral Refresh action uses the local `action_refresh` key. Windows-only copy and messages without translated equivalents still need a language review.

## Verification

Run `dotnet test tests/Nuvio.Tests/Nuvio.Tests.csproj --filter FullyQualifiedName~Localization` from the checkout. The tests check unique key mappings, 30 distinct resource sets, all typed labels, representative counts, script and regional fallback, placeholder order and percent escaping. The neutral resources ship in `Nuvio.Application.dll`. An isolated x64 Release publish produced 29 culture-specific `Nuvio.Application.resources.dll` files.

A private WinUI test host rendered the actual player and sign-in views with simulated playback in Traditional Chinese, Brazilian Portuguese, Turkish and Arabic. It switched only the test process UI culture. The synthetic chapter names below intentionally remain unchanged.

[Traditional Chinese sign-in](reference/stage5/zh-TW-login.png) · [Brazilian Portuguese player](reference/stage5/pt-BR-chapters.png)

# Windows UI languages

The app selects labels using the process UI language on startup. The [locale resolver](../src/Nuvio.Domain/Localization/UiLocale.cs) maps language, script and region to 30 resource sets. Traditional Chinese is selected for `zh-Hant`, Taiwan, Hong Kong and Macao. An explicit script takes precedence over the region. Brazil uses `pt-BR` and other Portuguese regions use `pt`. An unavailable translation falls back to the existing English wording.

The [neutral resources](../src/Nuvio.Application/Localization/Labels.resx) contain 281 control and format keys plus two plural families. The [pinned Compose resources](https://github.com/yilmazcabuk/nuvio-desktop/tree/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/composeResources) supply 257 labels and both plural families. Refresh uses the local `action_refresh` key. All 30 sets supply the 23 Windows-specific labels under `windows_`. Neutral entries record the source key in a comment. C# identifiers use PascalCase.

Plural quantities share a base key with a quantity suffix. Missing quantity forms use the language’s `other` form first. Missing plural families use English quantity rules. The formatter supports positional or sequential integer and string placeholders, escaped percent signs and literal argument values.

The translated controls include sign-in, profile selection, player menus, chapter counts, audio and subtitle settings, Home navigation, episode badges and downloads. Provider data, filenames and titles retain their original spelling. The shell and profile dialogs follow the resolved locale’s reading direction. Brand artwork, the play glyph, video, seek direction, elapsed time, duration, email addresses and transport order retain their original orientation. Live language switching is outside this pass.

Stage 6 covers the remembered-profile setting, release channels, Guest startup, populated Home, library search, profile PIN actions, series details, episode selection and player shortcuts. Some Windows dialogs, advanced player options and error messages still contain English text. The new translations have not received a native-speaker review for every language.

## Verification

Run `dotnet test tests/Nuvio.Tests/Nuvio.Tests.csproj --filter FullyQualifiedName~Localization` from the checkout. The [tests](../tests/Nuvio.Tests/Localization/UiStringsTests.cs) check unique key mappings, all 30 resource sets, typed labels, representative plural counts, script and regional fallback, placeholder counts and types, reordering and percent escaping. They also verify the XAML text properties, brand asset paths and direction of playback controls. The neutral resources ship in `Nuvio.Application.dll`. An isolated x64 Release publish produced 29 culture-specific `Nuvio.Application.resources.dll` files.

The Stage 6 private desktop check rendered six WinUI states in each of Arabic (Egypt), Greek and German at a 1240 × 800 client size. It checked empty and populated Guest Home, series details, the profile picker, a locked profile and the player. The catalog title included a literal format token. The fixture used temporary local data, a scripted account and simulated playback. Only the test process changed language.

A private WinUI test host rendered the actual player and sign-in views with simulated playback in Traditional Chinese, Brazilian Portuguese, Turkish and Arabic. It switched only the test process UI culture. The synthetic chapter names below intentionally remain unchanged.

[Traditional Chinese sign-in](reference/stage5/zh-TW-login.png) · [Brazilian Portuguese player](reference/stage5/pt-BR-chapters.png)

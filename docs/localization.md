# Windows UI languages

The app selects labels using the process UI language on startup. The [locale resolver](../src/Nuvio.Domain/Localization/UiLocale.cs) maps language, script and region to 30 resource sets. Traditional Chinese is selected for `zh-Hant`, Taiwan, Hong Kong and Macao. An explicit script takes precedence over the region. Brazil uses `pt-BR` and other Portuguese regions use `pt`. An unavailable translation falls back to the existing English wording.

The [neutral resources](../src/Nuvio.Application/Localization/Labels.resx) record each source key in a comment. The [pinned Compose resources](https://github.com/yilmazcabuk/nuvio-desktop/tree/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/composeResources) supply shared labels and plural families. Windows-specific source keys use `windows_`. Refresh uses the local `action_refresh` key. Keep the PascalCase identifiers in [LabelKey](../src/Nuvio.Application/Localization/LabelKey.cs) in sync with the translated resources.

Plural quantities share a base key with a quantity suffix. Missing quantity forms use the language’s `other` form first. Missing plural families use English quantity rules. The formatter supports positional or sequential integer and string placeholders, escaped percent signs and literal argument values.

The shell and profile dialogs follow the resolved locale’s reading direction. Brand artwork, video, player controls, seek direction, time values and email addresses keep their original orientation. Signed subtitle offsets keep the sign on the left in both reading directions. Provider data, filenames and titles retain their original spelling.

Restart the app after changing the Windows UI language. Check that the selected icon, color and tracks are unchanged. Some provider dialogs still contain English strings. Native-speaker review of the translations remains open.

## Verification

Run `dotnet test tests/Nuvio.Tests/Nuvio.Tests.csproj --filter FullyQualifiedName~Localization` from the checkout. The [tests](../tests/Nuvio.Tests/Localization/UiStringsTests.cs) check unique key mappings, matching non-plural keys in all 30 resource sets, typed labels, integer plural categories, script and regional fallback, placeholder counts and types, reordering and percent escaping. They also verify the XAML text properties, brand asset paths and direction of playback controls. The neutral resources ship in `Nuvio.Application.dll`. An isolated x64 Release publish produced 29 culture-specific `Nuvio.Application.resources.dll` files.

Use the [native dialog checks](design-checks.md) to inspect long labels and right-to-left layouts without changing the system language. Run the [player checks](player-controls.md#repeatable-checks) with `--check-player-controls-rtl` to exercise the Arabic controls.

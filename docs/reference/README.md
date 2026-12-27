# Windows visual references

## Comparison at 150% scale

| Screen | Kotlin | WinUI 3 |
| --- | --- | --- |
| Sign-in | [Original](sign-in.png) | [Preview](winui/sign-in.png) |
| Guest Home | [Original](home.png) | [Preview](winui/home.png) |
| Catalog details | Capture pending | [Preview](winui/catalog-details.png) |

The WinUI captures use a 1920 × 1230 window including the system frame. Start the [published client](../../README.md#try-the-preview) with no arguments for sign-in. Use the offline catalog for Home and select **View Details** for the first title. Capture Home before the carousel advances at eight seconds.

The Kotlin Home reference includes a version-specific update notice 102 pixels tall. WinUI leaves this out. Compare the title, metadata, two-line synopsis, action and shelf relative to the content area. The extra vertical space changes the backdrop crop. The native title bar, focus outlines, icon shapes and text rasterization also differ. These images cover a single display scale and window size.

## Kotlin reference setup

The [sign-in screen](sign-in.png) uses a fresh data folder. [Home](home.png) uses one local guest, ten invented titles in two loopback catalogs and five backgrounds from the API repository. Neither capture uses a signed-in account.

| Source | Revision |
| --- | --- |
| nuvio-desktop | `ad7db437e6bbc6d7416398f92fd6b36b89af4b23` |
| nuvio-core | `8bcee0ebf853a96df26ca6d71bb57fb09e8ef782` |
| nuvio-api | `1d6b9d1f94fb75a673167765e3caf52d2ce46edd` |

The capture used the existing x64 release app image in `composeApp/build/compose/binaries/main-release/app/Nuvio`. The matching local release artifact is `Nuvio-Windows-x64-0.1.44-beta.msi` (MSI version 1.1.44), SHA-256 `989D797DCEFA76A451BEE5B74E93022DF531EA5BA70C237EA2206475C9E9E9B4`. Keep this binary outside the repository.

## Reproduce

Use an interactive Windows session with the primary display at 150% and PowerShell 7.4 or newer. Place the old desktop release tree alongside this repository. The optional guest run needs Python 3 and the sibling API checkout for artwork. Run from this repository's root.

```powershell
./docs/reference/Capture-Desktop.ps1 -DesktopRoot ../nuvio-desktop
./docs/reference/Capture-Desktop.ps1 -DesktopRoot ../nuvio-desktop -GuestHome
```

Each run gives the launched process fresh app data, cache, WebView2 and Java home paths under the desktop checkout's ignored `build/winui-reference` directory. The script captures only the launched window after 8 and 15 seconds. Leave the window untouched and move the pointer outside it. Screenshots include the system frame. Only the guest catalog server runs locally. The old app may independently check for updates.

At 1280 × 820 logical units the window measured 1920 × 1230 pixels at 144 DPI. The empty form matched byte for byte across two launches at 15 seconds. Compare Home visually because the carousel advances and the update banner depends on available releases. These captures cover one display scale. They do not verify playback, saved sessions, motion or other window sizes.

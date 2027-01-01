![Nuvio for Windows with split player controls over a mountain lake at sunset](.github/social-preview.png)

# Nuvio WinUI

Nuvio is a Windows x64 media player built with C# and WinUI 3. Browse catalogs, organize your library, play local files and streams, save offline copies or join a watch party. Guests can use all twelve themes. Native accounts sync saved titles, streaming progress, watched status and profile preferences.

**Development preview.** See the [user guide](docs/guide.md), [developer documentation](docs/README.md) and [release checklist](docs/roadmap.md).

## Screenshots

The Home tab and Play button match the featured artwork. Here they pick up the teal from *A Blue Horizon* in the sample catalog.

![Nuvio Home with A Blue Horizon featured above Continue Watching cards and their progress bars](docs/reference/winui/featured-continue.png)

| Series details | Library |
| --- | --- |
| ![The Last Eclipse with a season picker and four episode thumbnails](docs/reference/winui/split-series.png) | ![Saved movies in a poster grid with filters for title type and watch status](docs/reference/winui/library-filters.png) |

| Player controls | Appearance settings |
| --- | --- |
| ![Player timeline above separate groups for volume, playback and viewing options](docs/reference/winui/split-player.png) | ![Top bar and sidebar previews with the Violet theme selected](docs/reference/winui/settings-sections.png) |

<details>
<summary>See how the layout adapts to narrow windows</summary>

| Home | Series details | Library |
| --- | --- | --- |
| ![Compact Home with icon tabs and a featured title pager](docs/reference/winui/featured-eclipse-compact.png) | ![Series description and actions stacked above the episode list](docs/reference/winui/split-series-compact.png) | ![Two-column library with compact filter and sort buttons](docs/reference/winui/library-filters-compact.png) |

</details>

## Design system

Explore the [WinUI design system](docs/design-system.md) or run `./tools/Show-DesignSystem.ps1` to try the split controls and all twelve profile themes in the Featured and Playback views. Use `-Screens` to render desktop and compact previews of sign-in, Home, Details, Settings and Library with offline sample data. Both modes leave your accounts and preferences untouched.

## Build on Windows x64

Use Git LFS and a .NET 11 SDK matching [global.json](global.json). Run the following in PowerShell from the repository root.

```powershell
git lfs pull
dotnet restore Nuvio.slnx --locked-mode
dotnet run --file tools/VerifyPublish.cs -- --native
dotnet build Nuvio.slnx -c Release --no-restore
dotnet test tests/Nuvio.Tests -c Release --no-build
dotnet publish src/Nuvio.Desktop -c Release -r win-x64 --self-contained true --no-restore -p:DebugType=None -o artifacts/win-x64
dotnet run --file tools/VerifyPublish.cs -- artifacts/win-x64
./artifacts/win-x64/Nuvio.Desktop.exe
```

Keep the publish folder together. It includes .NET, the Windows App SDK, WinUI views, localized resources, fonts and the [Flyleaf playback libraries](native/win-x64/FFmpeg/NOTICE.md). The [Windows workflow](.github/workflows/windows-ci.yml) checks the native hashes, builds the [preview MSI](docs/windows-installer.md) and compares the administrative image with the published files. The build requires no Kotlin, Java or Rust toolchain or sibling repository.

**Use the unpackaged preview to test alongside the Kotlin release.** The MSI shares its upgrade identity and will replace that installation. See [installer test results](docs/windows-installer.md#evidence-and-outstanding-checks) and the [Windows recovery procedure](docs/windows-installer.md#actual-installation-on-disposable-systems). Keep the archived Kotlin MSI outside both checkouts.

## Try the preview

- Select **Continue Without Account → Open video** to play a local file. In a populated profile, use **Library → Open video**. Removing an entry leaves the file on disk.
- Press Space to pause, Left or Right to seek, F for fullscreen and Escape to return.
- Open **Settings → On this PC** to preview an app icon, change Windows behavior or check for updates. Expand **Windows** or **Updates** in place. **Save** applies your changes.
- Follow the [user guide](docs/guide.md) to connect an account, install a streaming add-on or customize playback. Use a disposable account when testing changes that sync to a server.

### Try the offline fixtures

```powershell
$client = './artifacts/win-x64/Nuvio.Desktop.exe'
& $client --catalog (Resolve-Path tests/VisualFixtures).Path
& $client --play (Resolve-Path tests/Nuvio.Tests/Fixtures/resume.mp4).Path
& $client --guest
```

The first command opens an isolated offline catalog with ten synthetic titles. The second opens the test clip in the guest library. Close it after seeking, then use the third command to check Continue Watching and the resume time in Details. The catalog accepts an optional trailing `--play` with a full local file path to keep the test in its own profile.

## Boundaries and data

The [domain](src/Nuvio.Domain/) owns identity and progress rules. The [application layer](src/Nuvio.Application/) coordinates profile and playback workflows through ports. [Infrastructure](src/Nuvio.Infrastructure/), [Windows](src/Nuvio.Windows/) and [Media](src/Nuvio.Media/) contain the external implementations. [DesktopServices](src/Nuvio.Desktop/DesktopServices.cs) wires them to the WinUI client. [Architecture tests](tests/Nuvio.Tests/Architecture/DependencyTests.cs) check references, core API use and direct adapter calls in UI code.

Preview files live under `%LOCALAPPDATA%\Nuvio.WinUI\Preview`. Guest, offline catalog and server/account/profile data have separate directories. Local file paths, playback IDs, positions, watch counts, pending history changes, preferences and optional search terms are plain JSON. Local video paths and playback stay on this PC. The history store excludes stream URLs. Windows DPAPI protects provider configurations, plugin snapshots, saved collections, cached catalogs, saved titles, pending library edits, transfer queues and optional refresh credentials for the current Windows user. Downloaded media and captions remain readable files.

The optional launch prompt stores one local target in `resume-{slot}.json`. It contains the profile slot, catalog flag, title ID or local path and any season and episode numbers. The app consumes it once and looks up the current position in that profile's history.

To rehearse an upgrade, use the [offline migration tool](docs/migration.md) on copies. Opening a staged workspace with `--profile-copy` uses a separate guest profile. It never signs in or uploads the imported rows. The optional session archive recovers encrypted files for the original Windows user. WinUI requires a fresh sign-in.

Sign-in is temporary by default. A remembered account needs a reachable server to refresh its session and open the library. Guest Home can reopen cached titles offline. Remote artwork and playback still need their respective services. For isolated test runs, set `$env:NUVIO_TEST_PROFILE = [Guid]::NewGuid().ToString('N')` before launching. Keep that value across restarts or remove it with `Remove-Item Env:NUVIO_TEST_PROFILE` to return to the regular preview.

Flyleaf presents video directly below native WinUI controls. See [playback performance](docs/player-performance.md), [player controls](docs/player-controls.md), [Windows integration](docs/windows-integration.md) and [UI languages](docs/localization.md) for tested paths and remaining hardware checks. Use the existing release for daily use until upgrade and recovery testing is complete.

## References

The [visual fixtures](docs/reference/README.md) pin the original sources. The app icon, wordmark, provider marks, JetBrains Sans files and short video fixture come from the desktop reference. The catalog artwork comes from the API reference. The longer test clip was generated from a solid color at four frames per second. Keep the [license](LICENSE) and review third-party notices and runtime redistribution before releasing an installer.

# Nuvio WinUI

This is the Windows client rewrite in C# and WinUI 3. The [solution](Nuvio.slnx) builds the core, platform adapters and desktop executable together. The existing Nuvio API remains a separately deployed service.

**Development preview.** You can watch local files, seek, close the app and resume. Native accounts can read their library. Remote titles currently open details only. See the [roadmap](docs/roadmap.md) and [35-area checklist](docs/rewrite-checklist.md) for the full migration.

## Build on Windows x64

Use Git LFS and a .NET 11 SDK matching [global.json](global.json). Run the following in PowerShell from the repository root.

```powershell
git lfs pull
dotnet restore Nuvio.slnx --locked-mode
dotnet build Nuvio.slnx -c Release --no-restore
dotnet test tests/Nuvio.Tests -c Release --no-build
dotnet publish src/Nuvio.Desktop -c Release -r win-x64 --self-contained true --no-restore -o artifacts/win-x64
./artifacts/win-x64/Nuvio.Desktop.exe
```

Keep the publish folder together. It contains the Windows App SDK runtime, .NET, compiled XAML, resource index, fonts and libmpv. The [Windows workflow](.github/workflows/windows-ci.yml) checks those files and the native binary hash. No Kotlin, Java or Rust toolchain or sibling repository is required to build the app.

## Try the preview

- Select **Continue Without Account** and **Open video**. In a populated profile, use **Library → Open video**. The app stores the path without copying the video. Removing the library entry leaves the file on disk.
- The player supports Space to pause, Left and Right to seek, M to mute, F for fullscreen and Escape to return. The existing progress rules ignore known durations below 121 seconds and mark titles watched at 90%. For a repeatable resume check, use the bundled 150-second silent blue clip.
- For a self-hosted account, open the upper-left menu to choose an HTTPS server or a local loopback server. The client requires native discovery v2 with API v1. Password, registration and device linking depend on server capabilities. A PIN-protected profile must be unlocked before its library loads.

```powershell
$client = './artifacts/win-x64/Nuvio.Desktop.exe'
& $client --catalog (Resolve-Path tests/VisualFixtures).Path
& $client --play (Resolve-Path tests/Nuvio.Tests/Fixtures/resume.mp4).Path
& $client --guest
```

The first command opens an isolated offline catalog with ten synthetic titles. The second opens the test clip in the guest library. Close it after seeking, then use the third command to check Continue Watching and the resume time in Details. The catalog accepts an optional trailing `--play` with a full local file path to keep the test in its own profile.

## Boundaries and data

The [domain](src/Nuvio.Domain/) owns identity and progress rules. The [application layer](src/Nuvio.Application/) coordinates profile and playback workflows through ports. [Infrastructure](src/Nuvio.Infrastructure/), [Windows](src/Nuvio.Windows/) and [Media](src/Nuvio.Media/) contain the external implementations. [DesktopServices](src/Nuvio.Desktop/DesktopServices.cs) wires them to the WinUI client. [Architecture tests](tests/Nuvio.Tests/Architecture/DependencyTests.cs) check references, core API use and direct adapter calls in UI code.

Preview files live under `%LOCALAPPDATA%\Nuvio.WinUI\Preview`. Each guest, offline catalog and server/account/profile combination has separate storage. Local paths and playback positions are stored in plain JSON. Account credentials stay in memory. Closing the app ends the session. This preview does not import existing Nuvio profiles or send playback progress to a server.

The renderer currently produces 1280 × 720 software-composited frames. Streaming providers, persistent sign-in, full sync, the rest of settings, advanced playback, hardware parity, profile migration and MSI upgrade testing remain open. Use the existing release for daily use.

## References

The [visual fixtures](docs/reference/README.md) pin the original sources. The app icon, wordmark, JetBrains Sans files, short video fixture and x64 libmpv binary come from the desktop reference. The catalog artwork comes from the API reference. The longer test clip was generated from a solid color at four frames per second. Keep the [license](LICENSE) and review third-party notices and runtime redistribution before releasing an installer.

# Windows integration

Open **Settings → On this PC** to preview any of the seven app icons on a sample taskbar. Expand [**Windows**](reference/winui/settings-windows.png) to change the close behavior, reduce motion or set up Discord activity. Choose **Save** to apply these preferences and the selected icon together. The original icon and normal exit are the defaults. Right-click the tray icon for status, play or pause, ten-second jumps, Open and Quit. Commands reuse the player controls, including watch party permissions. Closing exits if Windows cannot confirm a working notification icon. Explorer restarts trigger icon registration again. Active playback requests display and system wake on the window dispatcher. Pausing, stopping, an error, profile change and exit release the request.

**Update shortcuts** asks for confirmation. Confirming changes matching Desktop and Start menu shortcuts for this executable immediately, independently of **Save**. The adapter uses the Windows Shell Link interface and preserves the shortcut arguments. It skips other installations and never elevates. Machine-wide shortcuts, pinned taskbar links and protected files may retain the original icon.

## Privacy

The icon and close behavior apply to the local device. Discord activity requires a public application ID and explicit consent per profile. The app connects to local, same-user Discord pipes. It shares the browsing state, catalog title, episode and approximate play time. Local files appear as **Local video**. Paths, profile names, URLs and images are excluded. Disabling sharing, leaving a profile or quitting attempts to clear the activity before closing the pipe. There is no remote crash submission. A single local report contains the failing subsystem, UTC time, numeric error code and version. Review or clear it in **Settings → On this PC → Windows**.

## Launches

WinUI owns a byte-range lock under its Preview root and publishes an ephemeral loopback endpoint there. If the lock is held, a second process asks the owner to restore its window. A failed transfer exits without opening another writer. The endpoint proves possession of the per-run secret before a second WinUI process sends a private invite or manifest.

- `nuvio://downloads`, `nuvio://movie/tt1234` and `nuvio://details/series/tmdb:42` open the corresponding page after profile selection.
- `nuvio://party/ABC123` opens a [room preview](party.md) for a supported profile. You can choose your own source for the invited movie or episode, or join without video. Opening a link never reserves a seat or starts playback.
- `stremio://example.invalid/manifest.json` and corresponding Nuvio add-on links fill an HTTPS manifest. The user must explicitly connect.
- File paths, credentials, server changes and sign-in callbacks have no activation route. Links wait for the current modal dialog or player to close. Leaving an active profile discards pending navigation.

The old Kotlin client uses a different profile root. With no WinUI owner, a running Kotlin client can receive Downloads or canonical numeric IMDb and TMDB routes over its existing protocol. Query strings, party codes, configured providers and opaque IDs never cross this boundary. A normal WinUI launch still opens its own Preview root. The compatibility check never creates a Kotlin lock or edits the Kotlin profile.

## Verification

Run from the checkout on Windows with the pinned SDK.

```powershell
dotnet test tests/Nuvio.Tests -c Release --artifacts-path artifacts/windows5 --filter "FullyQualifiedName~Integration|FullyQualifiedName~Architecture"
dotnet build src/Nuvio.Desktop -c Release --artifacts-path artifacts/windows5
```

At `0c17199`, 41 selected checks passed. Synthetic fixtures used a random same-user named pipe for Discord, temporary real COM shortcuts including denied and foreign-target cases, and injected display wake calls. Activation tests covered owner exclusion, stale sockets, private URLs, the legacy wire format and lock release. A separate local probe loaded the packaged 1.1.44 Kotlin `DesktopSingleInstance` class in a disposable directory. The real Kotlin listener received focus and `nuvio://details/movie/tt1234` with a synthetic query stripped.

A private desktop run used a fresh `NUVIO_TEST_PROFILE` GUID in 32-digit form and the Release executable. Cold launch with `nuvio://downloads` waited for Guest. A second process restored the minimized window, filled a synthetic Stremio manifest and exited. After Cancel, a third launch opened Downloads in the original process. The Windows panel was inspected at 1920 × 1230 and 640 × 904. Saving with an empty Discord ID produced validation feedback. Saving Arctic blue with sharing disabled persisted the icon. Closing returned exit code zero and removed the IPC descriptor.

A separate single-thread probe loaded the Windows adapter from the final administrative image and used the native Windows execution-state call. The thread held system and display requests during playback (`0x80000003`) and released both on pause and disposal (`0x80000000`). The probe exited immediately without changing a power plan or waiting for a physical sleep transition.

Sandbox runs suppress real notification icons, shortcut changes, Discord connections, display wake and access to the old profile.

### Shell activation from an extracted MSI

Use the [administrative extraction and verification steps](windows-installer.md#build-and-inspect) first. Keep the extracted MSI database beside `PFiles64`. Set `$image` to the verified `PFiles64\Nuvio` directory. Publish the [self-contained test executable](windows-installer.md#non-installing-rehearsal), then invoke it directly.

```powershell
& ./artifacts/installer-check/InstallerImage.exe --isolated-activation $image
if ($LASTEXITCODE) { throw 'Private desktop activation failed.' }
```

The [isolated probe](../tests/InstallerImage/IsolatedActivation.cs) uses a private Windows desktop, a new test profile and a temporary, volatile current-user key outside `Software\Classes`. It passes a neutral local document and the key handle to [ShellExecuteEx](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/ns-shellapi-shellexecuteinfow). The test verb checks the desktop, ticket and profile before starting the verified client with one of two fixed command-line arguments, `nuvio://downloads` or `stremio://127.0.0.1:1/manifest.json`. Windows receives no URL for default-app resolution. The protocol phase stays at sign-in and uses local IPC. It never installs a provider or signs in.

On Windows x64 the probe through `da3ed10` passed six launches on the extracted WinUI image. For each scheme it verified a cold launch, a repeated launch while running and restoration of the minimized window by the opposite scheme. The [frame check](../tests/InstallerImage/Activation.cs) matched the Nuvio title and owner process ID because a transient WinUI window can appear first. The process loaded the bundled CLR and XAML libraries. The two owners exited cleanly, the IPC descriptors disappeared and only empty lock files remained before cleanup. The probe verified removal of each temporary class and deleted its sandbox. The [hosted rehearsal](windows-installer.md#evidence-and-outstanding-checks) separately verified the registered classes on both installed WinUI versions. Windows default-app selection and a physical tray restore remain on the [release checklist](roadmap.md).

### Offline playback from the image

The same command then runs the [offline playback probe](../tests/InstallerImage/InstalledPlayback.cs) in a separate temporary Guest. To exercise playback alone set `$env:NUVIO_PLAYBACK_ONLY = '1'` in the test process. The probe launches the x64 client twice with a System32-only search path, blocked external HTTP proxy, no Java or .NET home variables and the embedded silent 150-second clip. It checks the CLR, WinUI and FFmpeg module paths, rejects retired runtimes, reads the timer checkpoint and closes the app through its window. The second checkpoint must advance beyond both the first and the second launch's elapsed time. Each process must exit cleanly and retire its IPC endpoint.

The `ffe2284` probe against the `0bce7f5` MSI image recorded a 14,750 ms timer checkpoint, 15,000 ms on first exit and 19,000 ms after relaunch. Both clients used the expected local modules. The temporary sandbox was removed after verification. The host has developer tools installed.

### Explorer and display wake

The [native shell probe](../tests/PlayerControls.Native/WindowsShellChecks.cs) passed seven Windows checks. Reuse the [native test build](player-controls.md) with `--check-windows-shell`. Explorer accepted the temporary playback icon and paused tooltip. A synthetic callback to the probe's own window triggered Open, then a late callback after disposal produced no action. Windows reported both display and system wake during playback and released them at idle and disposal. Physical tray menu input, real sleep prevention, live Discord, monitor removal and native crash dumps still require separate checks.

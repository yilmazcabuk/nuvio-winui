# Windows integration

Open **Profile → Windows** to choose a window icon or close to the notification area. The original icon and normal exit are the defaults. Right-click the tray icon for status, play or pause, ten-second jumps, Open and Quit. Commands reuse the player controls, including watch party permissions. Closing exits if Windows cannot confirm a working notification icon. Explorer restarts trigger icon registration again. Active playback requests display and system wake on the window dispatcher. Pausing, stopping, an error, profile change and exit release the request.

**Update existing shortcuts** is a separate, immediate action. It changes the icon on matching current-user Desktop or Start menu shortcuts for this executable. The adapter uses the Windows Shell Link interface and preserves the shortcut arguments. It skips other installations and never elevates. Machine-wide shortcuts, pinned taskbar links and protected files may retain the original icon.

## Privacy

The icon and close behavior apply to the local device. Discord activity requires a public application ID and explicit consent per profile. The app connects to local, same-user Discord pipes. It shares the browsing state, catalog title, episode and approximate play time. Local files appear as **Local video**. Paths, profile names, URLs and images are excluded. Disabling sharing, leaving a profile or quitting attempts to clear the activity before closing the pipe. There is no remote crash submission. A single local report contains the failing subsystem, UTC time, numeric error code and version. Review or clear it in **Profile → Windows**.

## Launches

WinUI owns a byte-range lock under its Preview root and publishes an ephemeral loopback endpoint there. If the lock is held, a second process asks the owner to restore its window. A failed transfer exits without opening another writer. The endpoint proves possession of the per-run secret before a second WinUI process sends a private invite or manifest.

- `nuvio://downloads`, `nuvio://movie/tt1234` and `nuvio://details/series/tmdb:42` open the corresponding page after profile selection.
- `nuvio://party/ABC123` fills the companion form for a supported profile. Joining needs confirmation.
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

Sandbox runs suppress real notification icons, shortcut changes, Discord connections, display wake and access to the old profile. Explorer tray interactions, live Discord, OS protocol dispatch, hardware sleep prevention, physical monitor disconnect and native crash dumps remain separate release checks.

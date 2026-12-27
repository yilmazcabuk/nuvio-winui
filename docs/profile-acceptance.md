# Profile restart and playback ownership

## What the viewer sees

On a native server, opt in to **Stay signed in on this PC**. The profile picker then offers **Remember Last Profile**, initially off. Choose a profile to apply that setting. On restart, a matching unprotected profile opens directly. A locked profile opens at its PIN prompt. **Switch Profile** always presents the picker. To return to the picker on subsequent launches, clear the checkbox and select a profile.

Only the profile ID and slot accompany the remembered credential in the Windows user’s protected session. The [account service](../src/Nuvio.Application/Accounts/AccountService.cs) matches both against a fresh directory and repeats the owner and PIN policy check before opening a cache. A replaced profile or a different slot requires a fresh selection. PIN values stay out of the bookmark. Sign-out removes it with the saved credential. Guests and legacy sessions retain their existing behavior.

For an eligible local video, the player pauses and saves its position before showing **Open With**. Cancellation or failure restores the previous play state. After a successful dispatch the internal player remains paused. The [Windows chooser](../src/Nuvio.Windows/Integration/VideoFileLauncher.cs) reports dispatch only. It cannot supply the other app’s timeline. Nuvio keeps the handoff checkpoint in this case.

## Verification

Windows x64 checks used temporary profiles. No live account, association or server settings changed.

| Check | Result |
| --- | --- |
| [Profile lifecycle](../tests/Nuvio.Tests/Accounts/ProfileBookmarkTests.cs) · `fe60938` | A fresh account service read a DPAPI-protected session. The new profile survived credential rotation. A different slot or ID prevented automatic selection. A newly enabled PIN blocked stale access. Opt-out removed the bookmark. |
| [Native picker](../tests/PlayerControls.Native/ProfilePicker.Checks.cs) · `64d950a` | Nine checks passed. The WinUI checkbox, locked startup, rejected and accepted PINs, explicit switch, automatic unprotected entry and opt-out used an in-memory HTTP handler. The fixture recreated the service and picker in one process. |
| [Profile isolation](../tests/Nuvio.Tests/Accounts/ProfileLifetimeTests.cs) | Switching or failing a PIN challenge invalidated the previous selection. Late results after logout and superseded directory reads were rejected. |
| [External results](../tests/Nuvio.Tests/Playback/ExternalHandoffTests.cs) · `67df122` | A synthetic reporting launcher returned 75 seconds after close. A fresh store for the original account retained the exact opaque key and position. A second account with the same slot and file retained 32 seconds. No sync revision was queued. Repeated callbacks, stale completions and a cancelled launch could not replace the saved result. The real Windows adapter rejected a missing file before opening a dialog. |
| [Native controls](../tests/PlayerControls.Native/PlayerView.Checks.cs) · `843d76d` | All 34 controls checks passed in the isolated Debug host, including simulated success, cancellation while playing and cancellation while already paused. |

The Release test filter below passed 222 tests, including architecture and localization. Run it within the repository so the architecture tests can locate the solution. The [native check procedure](player-controls.md#repeatable-checks) builds the separate test host. To repeat the picker test, run that executable with `--check-profile-restore`. Each invocation replaces `player-checks.txt` beside the host.

```powershell
dotnet test tests/Nuvio.Tests -c Release --filter 'FullyQualifiedName~PlaybackCoordinatorTests|FullyQualifiedName~ExternalPlaybackTests|FullyQualifiedName~NativeAccountTests|FullyQualifiedName~Localization|FullyQualifiedName~Architecture'
```

## Remaining interactive check

Use a disposable Windows session with two video handlers. Play a local fixture in the installed build and invoke **Open With**. Cancel once while playing and once while paused. Check that both previous states return. Choose a handler for one launch, confirm that it opens the exact file and close it. Reopen Nuvio and verify the recorded launch position. The isolated desktop did not surface the system chooser, so actual OS selection and cancellation remain unverified. The reporting callback above exercises the application contract with a fixture.

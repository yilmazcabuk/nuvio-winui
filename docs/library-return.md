# Returning a saved library to Kotlin

The Windows migration tool at `177c004` returned an edited two-store guest copy to the packaged Kotlin desktop client’s **1.1.44** storage classes. The Kotlin reader showed the added series, omitted the removed movie and kept a queued deletion hidden. WinUI then read a second edit made by Kotlin. Both rollback checks recovered the original files byte for byte.

This was an offline storage check on Windows with .NET SDK 11.0.101 and Temurin 25.0.5. A Java harness loaded the packaged desktop, application and domain JARs. Each run used a separate synthetic AppData directory and checked the resolved storage path before accessing any store. The clients exchanged closed copies. The check used neither desktop UI, a signed-in account nor a server.

## What crossed the boundary

| Step | Observed result |
| --- | --- |
| Kotlin wrote the fixture | Slot 2 contained three stored titles. A queued deletion hid one series. A retained movie had a pending upsert, artwork, a custom list rank and seven list keys. The remaining movie could be removed. The event cursor was 900702. Slot 1 had its own title and language. |
| WinUI imported the copy | The guest saw two titles. Its local library had no pending writes, no inherited cursor and revision zero. An unchanged export matched the input hashes. |
| WinUI edited the guest | The saved-library service removed the clean movie and added a series with ID `guest:雪=#2`, name **Series 🌏: #2**, two genres, rating 8.5, a multiline description, landscape shape and save time 3000 ms. The settings service changed slot 2 audio from Turkish to Spanish. Neither operation queued a library write. |
| Kotlin read the export | The packaged storage reader decoded three records. The local library showed two. It retained both queues, the hidden record, cursor, list rank, list keys and other slot. The new series retained its display values and save time. Its poster and add-on URLs were absent. Both player sets survived, including punctuation, a newline, a backslash and Unicode. |
| Kotlin returned another edit | Kotlin replaced the new series with a movie saved at 4000 ms. A fresh WinUI import found the movie, retained Spanish audio and kept the deleted series hidden. An unchanged export matched both files written by Kotlin. |
| WinUI rejected a conflicting edit | Removing the movie with pending and private metadata failed before publishing an output directory. Rollback after the failure and rollback after the successful edit both matched the original two file hashes. The source files stayed unchanged. |

The comparison used [Kotlin’s stored library format][payload], [item serializer][item] and [profile load rules][state]. The packaged reader used `DesktopStorage`, `LibraryStorage`, `LibraryStoragePayloadCodec` and `LibraryLocalState.completeProfileLoad`. A matching pending upsert takes precedence over a pending deletion. IDs are case-sensitive after trimming. Type matching ignores case and outer whitespace. The guest never takes ownership of either queue.

## Verification

These SHA-256 digests identify the original synthetic files in this run. Java properties headers include the save time, so a new rehearsal produces different hashes. Compare each rollback with its own input.

| File | Input and both rollbacks |
| --- | --- |
| `nuvio_library.properties` | `9210c09872f9357b8a3997904b170746072ce2082ea49907e85d8b6ad57fd5cc` |
| `nuvio_player_settings.properties` | `fe06b7310f08c49a7bb2fda741567cb8cceb5c76542fec7b187c316f189190ea` |

Use the [closed-copy rehearsal](migration.md) for the CLI steps. The [library tests](../tests/Nuvio.Tests/Migration/LibraryMigrationTests.cs) exercise plaintext and protected payloads, identity conflicts, unknown fields, queue precedence, rejected deletions and rollback. The [properties tests](../tests/Nuvio.Tests/Migration/PropertiesMigrationTests.cs) cover [string sets][storage], duplicate definitions, continued lines, legacy plaintext and encrypted sibling keys. Run them on Windows with the other migration checks.

```powershell
dotnet test tests/Nuvio.Tests/Nuvio.Tests.csproj -c Debug --filter FullyQualifiedName~Nuvio.Tests.Migration
```

The automated suite uses synthetic .NET fixtures. The packaged Kotlin check was a separate local run. Do not use this evidence to replace a live profile or transfer a session.

[payload]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/library/LibraryStoragePayload.kt
[item]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/library/LibraryItemSerializer.kt
[state]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/application/src/commonMain/kotlin/com/nuvio/app/features/library/LibraryLocalState.kt#L149-L174
[storage]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopMain/kotlin/com/nuvio/app/core/storage/DesktopStorage.kt#L121-L142

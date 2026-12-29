# Details, shuffle and calendar

## Where the data comes from

Details starts with the selected title. Enabled add-ons that supplied that title are queried first. The original host IDs remain authoritative for streams and history. A mismatch, empty episode list or failed refresh retains the last usable series. Each profile uses separate protected snapshots under `Metadata/v1`, keyed by ordered provider configuration, content type, ID and language. Normal refresh intervals are six hours for a title and one day for an enriched season. The refresh button bypasses these intervals.

TMDB enrichment is optional. A deployment may supply a [TMDB read access token](https://developer.themoviedb.org/docs/authentication-application) through `NUVIO_TMDB_READ_TOKEN` at process launch. Keep it out of source control and diagnostics. The separate HTTPS client attaches the bearer only to the TMDB API host and refuses redirects. Without this token the application makes no TMDB requests. `NUVIO_TMDB_LANGUAGE` can override the Windows display language with a language or language-region code. A numeric `tmdb:` ID takes precedence over an add-on hint. [IMDb lookup](https://developer.themoviedb.org/reference/find-by-id) accepts one match of the requested media type. A selected season enriches matching episode numbers while retaining provider IDs, dates and missing artwork. The app shows the pinned TMDB mark and attribution with enriched results. This product uses the TMDB API but is not endorsed or certified by TMDB.

The episode shelf exposes season selection, streams, watch status and progress. The profile's blur preference also hides unwatched titles, scores and descriptions until revealed. Future episodes have no play or manual watched action. Shuffle considers released, numbered episodes across the series. It filters watched episodes unless requested, excludes duplicate positions and IDs and avoids an immediate repeat across cycle boundaries. The two cycle histories are independent. Profile-local positions survive a change of video ID. A reroll is an explicit new selection.

The calendar includes saved or previously played series. Release instants are mapped to the local time zone on each opening. The window retains up to 60 dated episodes per series and 62 days of history, reserving space for 30 upcoming episodes. Four series refresh concurrently. The next air time plus three hours, recent activity and a capped 30-minute to 24-hour failure backoff determine retries. Manual refresh retries immediately. Failed updates retain dated episodes and mark snapshots older than 60 days. Calendar and shuffle snapshots stay local.

## Credit portraits

More information shows directors or series creators and up to 12 cast members. Each person appears once, with their roles or character name beneath the portrait. Details reads photos from add-on credits, including `app_extras`, and [TMDB credit profiles](https://developer.themoviedb.org/reference/movie-credits) when enrichment is enabled. The portrait keeps its size while loading and shows initials if the image is missing.

For name-only credits from the public Cinemeta manifest on a numeric IMDb title, Details can send the credited name to `v3.sg.media-imdb.com`. This keyless suggestion endpoint is undocumented. A single exact person match with an image on `m.media-amazon.com` is required. Two people who share a name can still be confused if the service returns only one of them. The lookup skips private providers, localized and offline results, and Home previews. It sends no title ID, provider address or credentials. Successful URLs stay in a bounded in-memory cache for the active profile.

## Verification

The focused xUnit command is

```powershell
dotnet test tests/Nuvio.Tests/Nuvio.Tests.csproj -c Debug --artifacts-path artifacts/details-build --filter "FullyQualifiedName~Nuvio.Tests.Details|FullyQualifiedName~Nuvio.Tests.Calendar|FullyQualifiedName~Nuvio.Tests.Shuffle"
```

All 18 cases passed on Windows x64. They cover profile and configuration boundaries, invalid data, cache recovery, bearer separation, translations, local month and DST boundaries, retry, spoiler handling and shuffle persistence. TMDB replies were synthetic. There was no live TMDB account test.

The integrated Release build in `artifacts/stage4-app` opened on a private desktop using a disposable guest and a loopback catalog on 27 December 2026. Three processes exited with code 0. The ignored evidence is in `artifacts/details-build/probe`.

| Evidence | Observed result |
| --- | --- |
| [Episode shelf](reference/stage4/details.png) | Station Aurora season one loaded. Marking episode one watched changed the action to mark unwatched and moved Next Up to episode two. |
| [Shuffled episode](reference/stage4/shuffle.png) | Shuffle opened episode three with the provider's controlled stream choice. No stream was started. |
| [Calendar](reference/stage4/calendar.png) | Saving the series populated the calendar. Previous month showed November, next returned to December and Today offered Details and Streams for the released episode four. |

Other shuffle surfaces and user-facing TMDB credential management are outside this implementation.

## Cold launch follow-up

The private desktop harness exposed an intermittent native WinUI failure before Home first painted. Reusing a folder or hard-linking runtime DLLs obscured the failure. With independent copies of the entire Release publish and a fresh guest per run, three of three baseline launches exited with `0xc000027b`. No managed unhandled exception reached the diagnostic handlers. Initial navigation now runs on the low-priority UI dispatcher after the root's Loaded callback returns. All eight independent cold launches with this change painted Home and exited with code 0. The result isolates a timing dependency during the initial layout. It does not identify the internal WinUI call that failed.

The local baseline log is `NuvioMock-1cc5be0f.log`. The two follow-up logs are `NuvioMock-98c33b5b.log` and `NuvioMock-86603807.log`, all in `artifacts/details-build/probe`.

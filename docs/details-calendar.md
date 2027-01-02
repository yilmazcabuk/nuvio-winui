# Details and calendar

Choose **Settings → Appearance → Details page layout** for the current profile. **Compact** brings episodes and credits higher, places season buttons beside the heading when they fit and shows one line of each episode summary. Hover over a summary to read the full text. **Cinematic** gives artwork more room and shows up to three lines per summary. Saving a layout keeps the current title and season open.

## Where the data comes from

Details starts with the selected title. Enabled add-ons that supplied that title are queried first. The original host IDs remain authoritative for streams and history. A mismatch, empty episode list or failed refresh retains the last usable series. Each profile uses separate protected snapshots under `Metadata/v1`, keyed by ordered provider configuration, content type, ID and language. Normal refresh intervals are six hours for a title and one day for an enriched season.

When Details opens, a failed provider or translation lookup gets one automatic retry after half a second. Leaving the page cancels the retry. If loading still fails, Details offers **Try again** below the status message. A valid movie response with no credits is treated as complete.

If public Cinemeta metadata lacks an IMDb rating, the Home banner and Details can look up the exact title ID locally. The first missing score downloads [IMDb’s ratings file](https://data.imdb.com/non-commercial-datasets/) (about 9 MB) to `%LOCALAPPDATA%\Nuvio.WinUI\Preview\Ratings`. Nuvio reuses that file for 24 hours and refreshes it only on demand. The download sends no title ID or profile information. A failed refresh leaves the last copy available. The lookup never changes the saved library or substitutes another title’s score.

The dataset is for [personal, non-commercial use](https://help.imdb.com/article/imdb/general-information/can-i-use-imdb-data-in-my-software/G5JTRESSHJBBHTGX). Information courtesy of IMDb (https://www.imdb.com). Used with permission.

The **RT** badge shows the Rotten Tomatoes critics’ percentage. Select it to open the title on Rotten Tomatoes. The Home banner and Details use the [Tomatometer score recorded on Wikidata](https://www.wikidata.org/wiki/Q108403393), which may lag behind the live page. Hover over the score to see its date when available. Titles with only an audience score or no matching movie or series page have no RT badge.

Home and Details check saved scores as soon as you open a title. They share any lookup already in progress. When the Home banner settles, Nuvio also prepares the next slide’s score. An early lookup requires a matching public Cinemeta catalog entry or recent public metadata. Otherwise Nuvio waits for the displayed title’s provider to confirm the match.

Nuvio sends only the public title’s IMDb ID to the Wikidata Query Service. It keeps a successful match in the protected profile cache for one day and waits 15 minutes before retrying an empty result. Private add-ons and local files do not trigger this lookup.

TMDB enrichment is optional. A deployment may supply a [TMDB read access token](https://developer.themoviedb.org/docs/authentication-application) through `NUVIO_TMDB_READ_TOKEN` at process launch. Keep it out of source control and diagnostics. The separate HTTPS client attaches the bearer only to the TMDB API host and refuses redirects. Without this token the application makes no TMDB requests. `NUVIO_TMDB_LANGUAGE` can override the Windows display language with a language or language-region code. A numeric `tmdb:` ID takes precedence over an add-on hint. [IMDb lookup](https://developer.themoviedb.org/reference/find-by-id) accepts one match of the requested media type. A selected season enriches matching episode numbers while retaining provider IDs, dates and missing artwork. The app shows the pinned TMDB mark and attribution with enriched results. This product uses the TMDB API but is not endorsed or certified by TMDB.

On a series page, select a season pill to see its episodes. Details opens to the season in progress or the next episode's season when available. Specials follow the numbered seasons. Both the pills and episode cards wrap to fit the window. Use the page to scroll vertically. The scrollbar appears when the pointer is over Episodes.

Search in the title bar filters the current season. The profile's blur preference hides unwatched titles, scores and descriptions until revealed. Future episodes have no play or manual watched action. Released episodes show progress and support manual watch status changes.

The calendar includes saved or previously played series. Release instants are mapped to the local time zone on each opening. The window retains up to 60 dated episodes per series and 62 days of history, reserving space for 30 upcoming episodes. Four series refresh concurrently. The next air time plus three hours, recent activity and a capped 30-minute to 24-hour failure backoff determine retries. Manual refresh retries immediately. Failed updates retain dated episodes and mark snapshots older than 60 days. Calendar and shuffle snapshots stay local.

## Credit portraits, characters and filmographies

More information shows directors or series creators and up to 12 cast members. Each person appears once. Director or Creator takes priority when the same name also appears in the cast. Actors have their character name below the portrait when known. Missing characters leave that line blank. Portraits keep their size while loading and show initials if the image is missing.

Details reads photos, character names and person IDs from add-on credits, including `app_extras`, and [TMDB credits](https://developer.themoviedb.org/reference/movie-credits) when enabled. Older saved credits refresh once to recover previously discarded IDs. An unsuccessful refresh retains the saved copy.

For public Cinemeta credits on a numeric IMDb title, the visible Details page can fill gaps without a token. These background requests skip private providers, localized or offline results and Home previews.

- The undocumented IMDb suggestion endpoint at `v3.sg.media-imdb.com` receives a credited name. The app matches exact names and uses a person ID from the title's credits to distinguish namesakes. Without an ID only a single exact match qualifies. Photos must be hosted on `m.media-amazon.com`. Person IDs and photo URLs stay in a bounded in-memory cache for the active profile. A namesake can still be mistaken for the intended person when the ID is unavailable and the service returns only one match.
- The [Wikidata Query Service](https://www.wikidata.org/wiki/Wikidata:Data_access/en) receives the IMDb title ID. It returns cast IDs and character names where available. When roles are missing, the [MediaWiki REST API](https://www.mediawiki.org/wiki/API:REST_API/Reference) can supply the English Wikipedia article linked to that exact title. Only unambiguous actor and character pairs from simple cast lists qualify. Details links to the source article and license when displaying those credits.

Selecting a person opens a searchable grid of their other movies and series. When configured, [TMDB combined credits](https://developer.themoviedb.org/reference/person-combined-credits) uses the TMDB person ID. Otherwise Wikidata can look up a verified IMDb or TMDB person ID and return up to 500 movie and series credits with IMDb IDs. Results depend on provider coverage. Private add-ons that provide only names cannot populate this grid. The app never sends private names, manifest URLs or access tokens to these public lookups.

All titles groups the person's credits into Movies and Series, newest first within each section. Search hides empty sections. The Movies and Series filters each show one grid. Each poster shows the title, character and year. Multiple characters share one card. Crew-only credits and missing roles show the year directly beneath the title. The grid keeps the same poster height across a row. Character names belong to the credit and never enter the saved title or playback history.

TMDB supplies its cast characters with combined credits. Wikidata provides character qualifiers on the person's cast and voice performances. When those are incomplete the app reads at most one linked English Wikipedia page for the entire grid, preferring a [dedicated filmography](https://www.wikidata.org/wiki/Property:P1283) to the person's biography. A role must match the exact linked work in an acting table. Unlinked titles and conflicting matches stay unlabeled. Source and license links appear when the grid uses an article.

Selecting a poster opens its Details page. For IMDb-based catalogs only the selected TMDB result needs an external ID lookup. Back restores the grid, then the original title and portrait.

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

These screenshots document the earlier layout. The current Details page has season pills and a wrapping grid, and the Shuffle controls have been removed.

## Cold launch follow-up

The private desktop harness exposed an intermittent native WinUI failure before Home first painted. Reusing a folder or hard-linking runtime DLLs obscured the failure. With independent copies of the entire Release publish and a fresh guest per run, three of three baseline launches exited with `0xc000027b`. No managed unhandled exception reached the diagnostic handlers. Initial navigation now runs on the low-priority UI dispatcher after the root's Loaded callback returns. All eight independent cold launches with this change painted Home and exited with code 0. The result isolates a timing dependency during the initial layout. It does not identify the internal WinUI call that failed.

The local baseline log is `NuvioMock-1cc5be0f.log`. The two follow-up logs are `NuvioMock-98c33b5b.log` and `NuvioMock-86603807.log`, all in `artifacts/details-build/probe`.

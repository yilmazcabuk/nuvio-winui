# Tracking on Windows

Open **Settings → Connections → Tracking** on the active profile. Choose Trakt, Simkl or MDBList. Supply the application client ID, plus the application secret for Trakt, and approve the displayed device code on the service’s own site. Never enter a service password into Nuvio. MDBList needs write scope for list edits. Trakt uses `nuvio://auth/trakt` for renewal. Simkl needs a new code if its token expires.

**Show these lists on Home** selects one provider. **Share playback activity** is independent and off by default per connection. Only eligible catalog IDs, season and episode numbers and playback percentages go to the selected reporting services. Local files and arbitrary opaque playback keys stay private. Starting, pausing and stopping send transitions. Seeking restarts the Trakt report. Reports run independently and an uncertain scrobble is not replayed.

Use **Refresh** to fetch lists and recent history or retry pending changes. Add via a recognized title ID, select a title to remove or mark watched, and confirm destructive actions. Hidden lists stay hidden until restored. Simkl moves titles between statuses. Removing a Simkl list entry could erase history, so that operation is unavailable. A watched show is updated per episode.

## Contract coverage

The reference is the desktop `ad7db437e6bbc6d7416398f92fd6b36b89af4b23` tracking, Trakt, Simkl and MDBList features.

| Service | Behavior covered with synthetic responses |
| --- | --- |
| Trakt | Device flow, watchlist pagination, owned lists, episode reports, history, progress, hidden items and renewable sessions |
| Simkl | PIN flow, activity checks, movie, show and anime statuses, episode mapping, progress suppression for dropped or held shows and later rewatches |
| MDBList | Device flow, watchlist and owned, liked or external lists, cursor validation, optional-list fallback and hidden-list filtering |

A protected snapshot in the active profile stores tokens, cached rows and pending edits. Disconnect confirms local removal, including pending work. Trakt and MDBList revocation is best effort. A provider failure leaves other connections usable. An in-flight refresh for a previous source cannot replace the new source. Acknowledgments target the original edit revision, so an intervening change survives. Pending playback estimates expire after three minutes or confirmation.

## Verification

The [Windows settings capture](reference/stage4/tracking.png) shows the disconnected cards. The gradients, marks, dimensions and service names follow Kotlin `TrackingProviderCards.kt`. All three buttons open a setup form because this client accepts an application ID supplied by the user. The reference package disabled Simkl and MDBList when their application IDs were missing.

Run `dotnet test tests/Nuvio.Tests -c Release --filter FullyQualifiedName~Tracking`. The fixtures exercise HTTP request shapes through an in-process handler, local encrypted storage, failed and concurrent requests, profile boundaries and playback event ordering. No live provider credentials were used.

For visual checks, open a disposable preview guest with `--catalog tests/VisualFixtures`. Open **Settings → Connections → Tracking**, select each service and submit an empty client ID. Close Settings with **Cancel**. A private desktop run exercised 1920 × 1230, 1240 × 930, 810 × 1200 and 495 × 850 physical pixels at 150% scaling. At the narrowest size, scroll to see the three stacked provider buttons. The result covers the disconnected views. Live approval, provider-specific rate limits and full account history completeness remain unverified.

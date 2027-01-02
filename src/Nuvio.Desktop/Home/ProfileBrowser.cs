using System.Globalization;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Accounts;
using Nuvio.Application.Downloads;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Application.Party;
using Nuvio.Desktop.Cloud;
using Nuvio.Desktop.Downloads;
using Nuvio.Application.Playback;
using Nuvio.Application.Servers;
using Nuvio.Application.Streams;
using Nuvio.Desktop.Details;
using Nuvio.Desktop.Party;
using Nuvio.Desktop.Player;
using Nuvio.Desktop.Plugins;
using Nuvio.Desktop.Servers;
using Nuvio.Desktop.Streams;
using Nuvio.Domain.Party;
using Nuvio.Domain.Streams;

namespace Nuvio.Desktop.Home;

/// <summary>Navigation lifetime for an unlocked profile. Preserve the underlying feed and its scroll offsets.</summary>
internal sealed partial class ProfileBrowser
{
    private readonly ProfileServices profile;
    private readonly StreamSources streams;
    private readonly VideoPicker picker;
    private readonly ContentControl screen;
    private readonly ContentControl overlay;
    private readonly AppWindow window;
    private readonly HomeViewModel model;
    private readonly HomeView home;
    private readonly Nuvio.Application.Player.Controls.PlaybackSleepTimer playerSleepTimer = new();
    private PlaybackHost? playback;
    private StreamsView? sources;
    private bool cancelled;
    private bool busy;
    private bool returning;
    private bool automaticFullscreen;
    private bool Fullscreen => window.Presenter.Kind == AppWindowPresenterKind.FullScreen;

    public ProfileBrowser(ProfileServices profile, VideoPicker picker, ContentControl screen,
        ContentControl overlay, AppWindow window, HomeViewModel model, Action switchProfile, Action signOut)
    {
        this.profile = profile;
        streams = new StreamSources(profile.Catalog, profile.Plugins, TimeProvider.System, profile.Details.LookupTmdbAsync);
        this.picker = picker;
        this.screen = screen;
        this.overlay = overlay;
        this.window = window;
        this.model = model;
        model.DownloadQueue = profile.Downloads;
        home = new HomeView(model, window.Id, profile.Details);
        home.Avatar.Flyout.Opening += (_, _) => (CurrentPage as DetailsView)?.StopPreview();
        home.BackChanged += () => PageChanged?.Invoke();
        home.EnableTrailers(profile.Trailers);
        model.PropertyChanged += (_, change) =>
        {
            // Settings can be opened over Details. Back also restores mounted pages.
            if (cancelled || !string.IsNullOrEmpty(change.PropertyName)) return;
            foreach (var details in pages.Children.OfType<DetailsView>())
                details.ApplyPreferences(profile.Settings.Current);
        };
        model.ContinuationChanged += id =>
        {
            if (!cancelled && CurrentPage is DetailsView active &&
                (id == null || id == active.Entry.Title.ContentId) && model.Find(active.Entry) is { } updated)
                active.UpdateEntry(updated);
        };
        home.SetFullscreen(Fullscreen);
        home.ExitRequested += signOut;
        home.SwitchRequested += switchProfile;
        home.FullscreenRequested += ToggleFullscreen;
        home.DetailsRequested += entry => Inspect(entry);
        home.ContinueRequested += entry => Inspect(entry, true);
        home.ResumeRequested += entry => Inspect(entry, direct: true);
        home.SaveRequested += entry => RunAsync(() => model.SetSavedAsync(entry, !entry.InLibrary));
        if (profile.Party != null)
        {
            home.EnableParty();
            home.PartyRequested += () => OpenParty();
        }
        home.ServersRequested += ShowServers;
        home.CloudRequested += ShowCloud;
        home.CalendarRequested += ShowCalendar;
        home.PluginsRequested += () => RunAsync(async () =>
        {
            var dialog = new PluginDialog(profile.Plugins, profile.Sync?.Providers, model.Lifetime) { XamlRoot = screen.XamlRoot };
            home.SetCovered(true);
            try { await home.ShowProfileDialogAsync(dialog); }
            finally { if (!cancelled && CurrentPage == null) home.SetCovered(false); }
        });
        home.DownloadsRequested += ShowDownloads;
        home.PlayDownloadRequested += id => RunAsync(async () =>
        {
            try { await PlayAsync(await profile.Downloads.PlaybackAsync(id, model.Lifetime)); }
            catch (DownloadException ex)
            {
                if (cancelled) return;
                model.Error = ex.Message;
                model.RefreshDownloads();
            }
        });
        home.ProviderRequested += () => RunAsync(() => ConfigureAsync());
        home.RetryTitlesRequested += () => RunAsync(model.RetryTitlesAsync);
        home.SyncRequested += () => model.RequestSync(reconcile: true);
        home.OpenRequested += () => RunAsync(async () =>
        {
            if (await picker.ChooseAsync() is { } path && !cancelled)
                await PlayAsync(profile.Library.LocalPlayback(await model.AddAsync(path)));
        });
    }

    public void Start(string? video)
    {
        model.BeginProfileLoad();
        screen.Content = home;
        RunAsync(async () =>
        {
            var failed = true;
            try
            {
                await model.RestoreAsync();
                try { await profile.Plugins.LoadAsync(model.Lifetime); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    model.Error = "Couldn't read plugins for this profile. Review your repositories in Plugins.";
                }
                var hint = await profile.Prompt.ConsumeAsync(video == null && profile.Settings.Current.ResumePromptOnLaunch,
                    model.Lifetime);
                if (video == null)
                {
                    await model.ReloadAsync();
                    if (!cancelled)
                    {
                        home.OpenStartupPage();
                        home.OfferResume(hint);
                    }
                }
                else await PlayAsync(profile.Library.LocalPlayback(await model.AddAsync(video)));
                failed = false;
            }
            finally { model.EndProfileLoad(failed); }
            if (!cancelled) model.RequestSync();
        });
    }

    private string? PreviewArtwork(PartyMedia media)
    {
        var local = model.Find(media.CatalogEntry());
        return local?.Title.Poster ?? local?.CatalogPoster ?? local?.Title.Background ?? local?.CatalogBackdrop;
    }

    private async Task<string?> PreviewArtworkAsync(PartyMedia media, CancellationToken ct)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(model.Lifetime, ct);
        var details = await profile.Details.LoadAsync(media.CatalogEntry().Title, ct: request.Token);
        request.Token.ThrowIfCancellationRequested();
        return details.Data.Title.Poster ?? details.Data.Title.Background;
    }

    private async void OpenParty(string? code = null)
    {
        if (profile.Party == null)
        {
            model.Error = "Choose a signed-in profile with watch party support to join a room.";
            return;
        }
        PartyPreview? invitation = null;
        await RunCommandAsync(async () =>
        {
            var panel = new PartyPanel(profile.Party)
            {
                PreviewArtwork = PreviewArtwork,
                PreviewArtworkAsync = PreviewArtworkAsync
            };
            var dialog = new ContentDialog
            {
                XamlRoot = screen.XamlRoot, Content = panel,
                CloseButtonText = UiStrings.Current[LabelKey.ActionDone],
                Style = DesignMetrics.Style("SystemSettingsDialog")
            };
            ProfileDialogLayout.Apply(dialog, panel, maxWidth: 380);
            panel.WatchRequested += preview =>
            {
                invitation = preview;
                dialog.Hide();
            };
            if (code != null) panel.Prefill(code);
            home.SetCovered(true);
            try { await home.ShowProfileDialogAsync(dialog); }
            finally
            {
                panel.Detach();
                if (!cancelled && CurrentPage == null) home.SetCovered(false);
            }
        });
        if (invitation?.Media is { } media && !cancelled)
            Inspect(media.CatalogEntry(), invitation: invitation);
    }

    private async Task<bool> ConfigureAsync(string? address = null, bool forPlayback = false)
    {
        var dialog = new ProviderDialog(profile.Catalog, profile.Sync?.Providers, model.Lifetime) { XamlRoot = screen.XamlRoot };
        if (address != null) dialog.Prefill(address);
        if (forPlayback) dialog.ExplainPlayback();
        home.SetCovered(true);
        try { await home.ShowProfileDialogAsync(dialog); }
        finally
        {
            if (!cancelled && CurrentPage == null) home.SetCovered(false);
        }
        if (!dialog.Changed || cancelled) return false;
        model.Error = "";
        await model.ReloadAsync();
        if (profile.Catalog.Current is { Titles.Count: 0, Catalogs.Count: 0 } && model.Shelf.Count == 0)
            model.Error = "This add-on has no browsable movies or series. Choose another add-on in Settings.";
        return true;
    }

    private async void RunAsync(Func<Task> action) => await RunCommandAsync(action);

    private async Task RunCommandAsync(Func<Task> action)
    {
        if (busy || cancelled) return;
        busy = true;
        var origin = CurrentPage;
        restoreFocus = FocusedControl();
        screen.IsEnabled = overlay.IsEnabled = false;
        try { await action(); }
        catch (OperationCanceledException) when (cancelled) { }
        catch (LibrarySyncException error)
        {
            if (cancelled) return;
            ShowFeed();
            model.Error = error.Message;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or
            UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            if (cancelled) return;
            await ClosePlayerAsync();
            ShowFeed();
            if (model.LoadFailure != Visibility.Visible)
                model.Error = "Could not open the video or update this library. Check file access and try again.";
        }
        finally
        {
            busy = false;
            if (!cancelled)
            {
                screen.IsEnabled = overlay.IsEnabled = true;
                if (origin == CurrentPage || restoringPage) RestoreFocus();
            }
            restoreFocus = null;
            restoringPage = false;
            FollowPartyEpisode();
        }
    }

    private void Inspect(LibraryEntry entry, bool resume = false, bool direct = false, Episode? selected = null,
        PartyPreview? invitation = null)
    {
        if (busy || cancelled) return;
        entry = model.Find(entry) ?? entry;
        var autoPlay = direct || resume && !LibraryQuery.OpenContinuationDetails(entry, profile.Settings.Current.WatchAction);
        if (autoPlay && entry.File is { } local)
        {
            RunAsync(() => PlayAsync(profile.Library.LocalPlayback(local)));
            return;
        }
        var details = CreateDetails(entry);
        ShowOverlay(details);
        if (invitation != null) RunAsync(() => FindSourcesAsync(details, invitation: invitation));
        else if (selected != null) RunAsync(() => FindSourcesAsync(details, selected: selected));
        else if (autoPlay) RunAsync(() => FindSourcesAsync(details));
    }

    private DetailsView CreateDetails(LibraryEntry entry)
    {
        var details = new DetailsView(entry, model.CanEdit(entry), profile.Details, profile.Settings.Current);
        details.EnableArtwork(() => EditArtwork(details), model.Personal.ArtworkFor(entry));
        details.BackdropAccentChanged += () =>
        {
            if (!cancelled && CurrentPage == details)
                Settings.ProfileAppearance.SetArtworkAccent(details.BackdropAccent, transition: true);
        };
        if (entry.File == null)
        {
            details.PersonRequested += (origin, identities, person) =>
            {
                if (busy || cancelled || CurrentPage != details) return;
                var credits = new FilmographyView(home, profile.Details, origin, identities, person, details.BackdropAccent);
                credits.BackRequested += GoBack;
                credits.TitleRequested += title =>
                {
                    if (CurrentPage == credits) Inspect(new(title, null, null) { InLibrary = false });
                };
                ShowOverlay(credits);
            };
            details.EnableTrailers(profile.Trailers);
            details.MetadataChanged += () => UpdateProviderHint(details);
            UpdateProviderHint(details);
        }
        details.EpisodeRequested += episode => RunAsync(() => FindSourcesAsync(details, selected: episode));
        details.EpisodeWatchedRequested += (episode, watched) => RunAsync(() => EditHistoryAsync(details,
            profile.Library.MarkWatchedAsync(details.Entry, episode, watched, model.Lifetime)));
        details.BackRequested += (_, _) => GoBack();
        details.WatchedRequested += watched => RunAsync(() => EditHistoryAsync(details,
            profile.Library.MarkWatchedAsync(details.Entry, null, watched, model.Lifetime)));
        details.HiddenRequested += hidden => RunAsync(async () =>
        {
            if (details.Entry.HasNextUp && details.Entry.Completion is { } seed)
            {
                await profile.Settings.SetNextUpHiddenAsync(seed.Key, hidden, model.Lifetime);
                if (cancelled) return;
                model.RefreshNextUp();
                model.RequestSync(ProfileResources.Preferences);
            }
            else await EditHistoryAsync(details, profile.Library.SetHiddenAsync(details.Entry, hidden, model.Lifetime));
        });
        if (entry.File is { } video)
        {
            details.PlayRequested += (_, _) => RunAsync(() => PlayAsync(profile.Library.LocalPlayback(video)));
            details.SaveRequested += (_, _) => RunAsync(async () =>
            {
                await model.RemoveAsync(video);
                if (!cancelled) ShowFeed();
            });
        }
        else
        {
            details.SourcesRequested += (_, _) => RunAsync(() => FindSourcesAsync(details));
            details.SaveRequested += (_, _) => RunAsync(async () =>
            {
                await model.SetSavedAsync(details.Entry, !details.Entry.InLibrary);
                UpdateDetails(details);
            });
        }
        return details;
    }

    private async Task EditHistoryAsync(DetailsView details, Task edit)
    {
        string? warning = null;
        try { await edit; }
        catch (NextUpRestoreException error) { warning = error.Message; }
        if (cancelled) return;
        await model.ReloadAsync();
        if (cancelled) return;
        UpdateDetails(details);
        if (details.Entry.File == null)
            model.RequestSync(ProfileResources.History |
                (profile.Settings.HasPendingChanges ? ProfileResources.Preferences : ProfileResources.None));
        if (warning != null)
        {
            ShowFeed();
            model.Error = warning;
        }
    }

    private void UpdateDetails(DetailsView details)
    {
        if (cancelled) return;
        var updated = model.Find(details.Entry);
        if (updated == null) ShowFeed();
        else
        {
            details.UpdateEntry(updated);
            sources?.UpdateEntry(updated);
        }
    }

    private void UpdateProviderHint(DetailsView details) =>
        details.SetNeedsProvider(details.Entry.File == null && !streams.CanSearch(details.Entry.Title, details.TmdbId));

    private async Task FindSourcesAsync(DetailsView details, bool changeProvider = false, Episode? selected = null,
        bool configured = false, PartyPreview? invitation = null)
    {
        if (!configured && (changeProvider || !streams.CanSearch(details.Entry.Title, details.TmdbId)))
        {
            if (!await ConfigureAsync(forPlayback: true) || cancelled) return;
        }
        UpdateProviderHint(details);
        if (!streams.CanSearch(details.Entry.Title, details.TmdbId))
        {
            if (CurrentPage is StreamsView) GoBack();
            return;
        }
        ShowSources(details, selected, changeProvider, invitation);
    }

    private void ShowSources(DetailsView details, Episode? selected, bool changeProvider, PartyPreview? invitation = null)
    {
        var catalog = profile.Catalog.Current;
        sources?.Cancel();
        var title = details.Entry.Title;
        var audio = profile.Settings.Current.TrackLanguages()
            .ForContent(catalog?.OriginalLanguageFor(title) ?? title.OriginalLanguage)
            .AudioTargets(CultureInfo.CurrentUICulture.Name);
        var roomEpisode = suspendedParty?.Session.Snapshot?.Party?.Media;
        var choices = new StreamsView(details.Entry, streams, details.TmdbId, selected, changeProvider, audio, invitation,
            roomEpisode is { MetaType: "series" } ? roomEpisode : null);
        // Details stays mounted. Direct resume can reach Streams before the logo finishes loading.
        choices.SetTitleLogo(details.TitleLogo);
        choices.SetArtworkAccent(details.BackdropAccent);
        void UpdateStreamAccent()
        {
            choices.SetArtworkAccent(details.BackdropAccent);
            if (!cancelled && CurrentPage == choices)
                Settings.ProfileAppearance.SetArtworkAccent(choices.Accent, transition: true);
        }
        details.TitleLogoChanged += choices.SetTitleLogo;
        details.BackdropAccentChanged += UpdateStreamAccent;
        choices.Unloaded += (_, _) =>
        {
            details.TitleLogoChanged -= choices.SetTitleLogo;
            details.BackdropAccentChanged -= UpdateStreamAccent;
        };
        sources = choices;
        choices.BackRequested += (_, _) => GoBack();
        choices.DownloadsRequested += ShowDownloads;
        choices.ChangeProviderRequested += (_, _) => RunAsync(() =>
            FindSourcesAsync(details, true, choices.SelectedEpisode, invitation: choices.Invitation));
        choices.WatchedRequested += (episode, watched) => RunAsync(() => EditHistoryAsync(details,
            profile.Library.MarkWatchedAsync(details.Entry, episode, watched, model.Lifetime)));
        choices.DownloadRequested += (option, episode) => RunAsync(async () =>
        {
            try
            {
                var request = profile.Library.CatalogPlayback(details.Entry.Title, option, episode, catalog);
                await profile.Downloads.EnqueueAsync(request, model.Lifetime);
                if (!cancelled) choices.NotifyDownload(UiStrings.Current[LabelKey.WindowsDownloadAdded], success: true);
            }
            catch (DownloadException ex) { if (!cancelled) choices.NotifyDownload(ex.Message, success: false); }
        });
        choices.PlayRequested += (plan, episode) => RunAsync(() =>
        {
            if (CurrentPage != choices) return Task.CompletedTask;
            var episodes = choices.Episodes ?? details.LoadedTitle?.Episodes.Select(row => row.Video).ToArray() ?? [];
            var menu = new PlaybackSources(streams, details.Entry.Title, details.TmdbId, episode, episodes, profile.Details.Now);
            var request = profile.Library.CatalogPlayback(details.Entry.Title, plan.Current, episode, catalog);
            return PlayAsync(request.Continuing(pendingReplacement),
                plan, context: new(details, menu), invitation: choices.TakeInvitation());
        });
        ShowOverlay(choices);
    }

    private void ShowServers()
    {
        if (busy || cancelled || CurrentPage is ServersView) return;
        var servers = new ServersView(profile.Servers);
        servers.BackRequested += (_, _) => GoBack();
        servers.PlayRequested += async server =>
        {
            if (cancelled || busy || playback != null || !ReferenceEquals(CurrentPage, servers))
            {
                await server.DisposeAsync();
                return;
            }
            RunAsync(() => PlayAsync(server.Request, server: server));
        };
        ShowOverlay(servers);
    }

    private void ShowCloud()
    {
        if (busy || cancelled) return;
        var cloud = new CloudView(profile.Cloud);
        cloud.BackRequested += (_, _) => GoBack();
        cloud.DownloadsRequested += ShowDownloads;
        cloud.PlayRequested += request => RunAsync(() => PlayAsync(request));
        cloud.DownloadRequested += request => RunAsync(async () =>
        {
            try
            {
                await profile.Downloads.EnqueueAsync(request, model.Lifetime);
                if (!cancelled) cloud.NotifyDownload(UiStrings.Current[LabelKey.WindowsDownloadAdded], success: true);
            }
            catch (DownloadException ex) { if (!cancelled) cloud.NotifyDownload(ex.Message, success: false); }
        });
        ShowOverlay(cloud);
    }

    private void ShowCalendar()
    {
        if (busy || cancelled) return;
        var view = new Calendar.CalendarView(model.Entries, profile.Details, profile.Settings.Current);
        view.BackRequested += (_, _) => GoBack();
        view.OpenRequested += (entry, episode) => Inspect(entry, selected: episode);
        ShowOverlay(view);
    }

    private void ShowDownloads()
    {
        if (busy || cancelled) return;
        var downloads = new DownloadsView(profile.Downloads);
        downloads.ToggleFullscreen += ToggleFullscreen;
        downloads.SetFullscreen(Fullscreen);
        downloads.BackRequested += (_, _) => GoBack();
        downloads.PlayRequested += request => RunAsync(() => PlayAsync(request));
        ShowOverlay(downloads);
    }

    private void ToggleFullscreen()
    {
        window.SetPresenter(Fullscreen ? AppWindowPresenterKind.Default : AppWindowPresenterKind.FullScreen);
        home.SetFullscreen(Fullscreen);
    }

    private async Task PlayAsync(PlaybackRequest request, StreamPlan? plan = null, ServerPlayback? server = null,
        PlayerContext? context = null, bool switching = false, PartyPreview? invitation = null)
    {
        if (cancelled || playback != null) return;
        if (invitation != null && (profile.Party == null || invitation.Media == null ||
            PartyMedia.From(request.Session)?.Key != invitation.Media.Key)) return;
        bool SeatMatches() => suspendedParty == null || suspendedParty.Session.Snapshot?.Party is { } room &&
            room.Media.Key == PartyMedia.From(request.Session)?.Key;
        if (!SeatMatches()) return;
        home.StopPreview();
        if (CurrentPage is DetailsView details) details.StopPreview();
        await profile.Trailers.StopAsync();
        if (cancelled) return;
        playback = new PlaybackHost(profile.CreatePlayback(request.Session), profile.Tracking,
            server, window: window, alignment: profile.Alignment,
            subtitles: server == null ? profile.CreateSubtitles(request.Session, plan?.Current) : null);
        playback.Customization = profile.Settings.Current.Player;
        playback.SleepTimer = playerSleepTimer;
        playback.ToggleFullscreen += ToggleFullscreen;
        playback.SaveFailed += () => model.Notices.ReportPlayback(request.Session, saved: false);
        playback.FinalCheckpointSaved += () => model.Notices.ReportPlayback(request.Session, saved: true);
        playback.CheckpointSaved += () =>
        {
            model.Notices.ReportPlayback(request.Session, saved: true);
            if (request.Session.IsCatalog) model.RequestSync(ProfileResources.History);
        };
        playback.Back += ReturnFromPlayback;
        if (context != null) AttachSources(playback, context);
        if (ExternalPlayback.Available(request))
        {
            var host = playback;
            host.CanOpenExternal = true;
            host.OpenExternal += () => RunAsync(async () =>
            {
                if (host != playback) return;
                try
                {
                    await host.HandoffAsync(request, new Nuvio.Windows.Integration.VideoFileLauncher(
                        Microsoft.UI.Win32Interop.GetWindowFromWindowId(window.Id)));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Runtime.InteropServices.COMException)
                {
                    if (!cancelled && CurrentPage is PlayerView player) player.NotifyLaunchFailure();
                }
            });
        }
        if (!switching && !Fullscreen && profile.Settings.Current.StartFullscreen)
        {
            automaticFullscreen = true;
            ToggleFullscreen();
        }
        PlayerView? player;
        try
        {
            var opening = invitation != null || suspendedParty != null ? request.ForParty() : request;
            player = await playback.OpenAsync(opening, Fullscreen);
        }
        catch (Exception error) when (suspendedParty != null && context != null &&
            error is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or
                System.Runtime.InteropServices.COMException)
        {
            // A decoder can reject the source before a PlayerView exists to offer Retry.
            pendingReplacement = request.Transition;
            await ClosePlayerAsync();
            if (cancelled || suspendedParty?.Session.Snapshot?.Party == null) return;
            if (CurrentPage is PlayerView) RemoveSources(keepParty: true);
            ShowSources(context.Details, context.Sources.Current, changeProvider: false);
            sources?.NotifySourceFailed();
            return;
        }
        if (player == null || cancelled) return;
        if (!SeatMatches())
        {
            // The newly opened player is still paused. The command's completion will
            // redirect the chooser to the latest episode or release the expired seat.
            await ClosePlayerAsync();
            return;
        }
        if (server == null && request.Session.IsCatalog && profile.Party != null)
        {
            player.PreviewArtwork = PreviewArtwork;
            player.PreviewArtworkAsync = PreviewArtworkAsync;
            var seat = TakeSuspendedParty();
            player.EnableParty(profile.Party, request.Session, seat);
            if (seat != null) sources?.ReleaseRoomEpisode();
            if (player.CurrentParty is { } party && party != seat?.Session)
                party.EpisodeChanged += QueueEpisodeChange;
            if (invitation != null) player.JoinPartyWhenReady(invitation);
        }
        else DiscardSuspendedParty();
        player.ReturnsToStreams = context != null && sources != null;
        // A server session or transfer preview may have closed along with its player.
        if (server == null && (switching || context != null || CurrentPage is null or DetailsView))
        {
            player.RetryRequested += () => RunAsync(async () =>
            {
                if (CurrentPage != player) return;
                await ReplaceSourceAsync(request, plan, context);
            });
        }
        if (plan != null)
        {
            player.Sample += OnStarted;
            player.PlaybackFailed += () =>
            {
                if (cancelled || busy || !ReferenceEquals(CurrentPage, player) || !plan.AdvanceAfterFailure()) return;
                RunAsync(() => ReplaceSourceAsync(new(request.Session, plan.Current.Url, request.OriginalLanguage),
                    plan, context));
            };

            void OnStarted(Nuvio.Application.Player.PlaybackSnapshot state)
            {
                if (!state.CanReportProgress || state.Position <= TimeSpan.Zero) return;
                plan.Started();
                player.Sample -= OnStarted;
            }
        }
        ShowOverlay(player);
    }

    private void ReturnFromPlayback()
    {
        if (returning || cancelled) return;
        RunAsync(async () =>
        {
            returning = true;
            try
            {
                var streamed = sources != null;
                await ClosePlayerAsync();
                if (cancelled) return;
                await model.ReloadAsync();
                if (cancelled) return;
                GoBack();
                if (streamed) model.RequestSync(ProfileResources.History);
            }
            finally { returning = false; }
        });
    }

    private async Task ClosePlayerAsync(bool exitingApp = false, bool switching = false)
    {
        if (playback == null) return;
        try { await playback.CloseAsync(exitingApp); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { /* PlaybackHost already reported the failed save. */ }
        finally
        {
            playback = null;
            if (!cancelled) await profile.Downloads.EndPreviewAsync();
            if (!switching)
            {
                playerSleepTimer.Cancel();
                if (automaticFullscreen && !cancelled && Fullscreen) ToggleFullscreen();
                automaticFullscreen = false;
            }
        }
    }

    public void Cancel()
    {
        cancelled = true;
        DiscardSuspendedParty();
        sources?.Cancel();
        home.SetCovered(true);
        if (CurrentPage is DetailsView details) details.StopPreview();
        model.Cancel();
    }

    public async Task StopAsync(bool exitingApp = false)
    {
        Cancel();
        try { await Task.WhenAll(home.DialogClosed, profile.Trailers.StopAsync(), ClosePlayerAsync(exitingApp), model.WhenIdleAsync(), profile.Downloads.StopAsync()); }
        finally
        {
            profile.Alignment.ReleaseFiles();
            profile.Tracking?.Dispose();
            profile.Plugins.Dispose();
            profile.Cloud.Dispose();
        }
    }
}

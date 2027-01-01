using Nuvio.Application.Settings;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;
using Nuvio.Infrastructure.Settings;

namespace Nuvio.Tests.Settings;

public sealed class ProfileSettingsSyncTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-sync-settings-");
    private readonly Remote server = new();
    private ProfileSettingsService Open(string device = "a") =>
        new(new JsonProfileSettingsStore(Path.Combine(root.FullName, device)), server, 2);

    [Fact]
    public async Task WatchControlsMergeIndependentlyWhenDevicesEditOffline()
    {
        var first = Open();
        var second = Open("b");
        await first.SaveAsync(new(WatchStyle: ContinueWatchingStyle.Wide, PreferFurthestEpisode: false,
            UseEpisodeThumbnails: false, BlurNextUp: true, ResumePromptOnLaunch: false));
        await second.SaveAsync(new(WatchAction: ContinueWatchingAction.Details, ShowUnairedNextUp: false,
            WatchOrder: ContinueWatchingOrder.Streaming, ShowPremieres: false));
        await first.SyncAsync();
        await second.SyncAsync();
        var restarted = Open();
        Assert.True(await restarted.SyncAsync());
        Assert.Equal(new ProfileSettings(WatchStyle: ContinueWatchingStyle.Wide, PreferFurthestEpisode: false,
            WatchAction: ContinueWatchingAction.Details, UseEpisodeThumbnails: false,
            ShowUnairedNextUp: false, WatchOrder: ContinueWatchingOrder.Streaming, ShowPremieres: false,
            BlurNextUp: true, ResumePromptOnLaunch: false), restarted.Current);
        Assert.Equal(restarted.Current, second.Current);
        Assert.False(restarted.HasPendingChanges);
    }

    [Fact]
    public async Task MissingRemoteDoesNotSeedAnUntouchedProfile()
    {
        var client = Open();
        Assert.False(await client.SyncAsync());
        Assert.Null(server.Saved);
        Assert.Empty(root.GetFileSystemInfos());
        Assert.Equal(0, server.Uploads);
    }

    [Fact]
    public async Task GuestsStayLocal()
    {
        var guest = new ProfileSettingsService(new JsonProfileSettingsStore(root.FullName));
        await guest.SaveAsync(new(StartFullscreen: true));
        Assert.False(guest.HasPendingChanges);
        Assert.False(await guest.SyncAsync());
    }

    [Fact]
    public async Task IndependentClientsRebaseDisjointEditsAcrossAnInterruptedUpload()
    {
        var first = Open();
        var second = Open("b");
        await first.SaveAsync(new(RotationSeconds: 30));
        await first.SyncAsync();
        Assert.True(await second.SyncAsync());
        Assert.Equal(first.Current, second.Current);
        Assert.False(second.HasPendingChanges);
        await second.SaveAsync(second.Current with { StartFullscreen = true, Filter = LibraryFilter.Watched });
        server.BeforeAck = _ => throw new IOException();
        await Assert.ThrowsAsync<IOException>(() => second.SyncAsync());
        Assert.True(second.HasPendingChanges);

        server.BeforeAck = null;
        await first.SaveAsync(first.Current with { RotationSeconds = 20, Sort = LibrarySort.TitleDescending });
        await first.SyncAsync();
        var restarted = Open("b");
        await restarted.LoadAsync();
        Assert.True(restarted.HasPendingChanges);
        Assert.True(await restarted.SyncAsync());
        Assert.False(restarted.HasPendingChanges);
        Assert.True(await first.SyncAsync());
        Assert.Equal(new ProfileSettings(RotationSeconds: 20, StartFullscreen: true,
            Sort: LibrarySort.TitleDescending, Filter: LibraryFilter.Watched), first.Current);
        Assert.Equal(first.Current, restarted.Current);
        Assert.Equal(first.Current, server.Saved);
        Assert.Equal(3, server.Uploads);
    }

    [Fact]
    public async Task ThemeChangesMergeWithRemoteEditsWithoutUploadingLocalSearches()
    {
        var first = Open();
        var second = Open("b");
        await first.SaveAsync(new(ColorTheme: ProfileTheme.Violet, RecentSearchesEnabled: true));
        await first.RecordSearchAsync("private search", true);
        await second.SaveAsync(new(Amoled: true, DesktopNavigation: DesktopNavigationLayout.Sidebar));
        await second.SyncAsync();

        var restarted = Open();
        await restarted.SyncAsync();
        Assert.True(await second.SyncAsync());
        Assert.Equal(new ProfileSettings(Amoled: true, ColorTheme: ProfileTheme.Violet, RecentSearchesEnabled: true,
                DesktopNavigation: DesktopNavigationLayout.Sidebar),
            second.Current);
        Assert.Empty(second.RecentSearches);
        Assert.Equal("private search", Assert.Single(restarted.RecentSearches));
        await restarted.RecordSearchAsync("private too", true);
        Assert.False(restarted.HasPendingChanges);
        Assert.False(await restarted.SyncAsync());
        Assert.Equal(2, server.Uploads);
    }

    [Fact]
    public async Task OfflineAmbientEditsMergePerControlAndCanBeReset()
    {
        var first = Open();
        var second = Open("b");
        await first.SaveAsync(new() { Ambient = new(Intensity: 100, Motion: false, Home: false, Streams: false) });
        await second.SaveAsync(new() { Ambient = new(Enabled: false, Player: false, Details: false, Browse: false, Other: false) });
        await first.SyncAsync();
        var restarted = Open("b");
        Assert.True(await restarted.SyncAsync());
        Assert.True(await first.SyncAsync());
        Assert.Equal(new AmbientSettings(Enabled: false, Intensity: 100, Motion: false, Player: false, Home: false,
            Details: false, Streams: false, Browse: false, Other: false), first.Current.Ambient);
        Assert.Equal(first.Current, restarted.Current);

        await first.SaveAsync(new());
        await Open().SyncAsync();
        Assert.True(await restarted.SyncAsync());
        Assert.Equal(new AmbientSettings(), restarted.Current.Ambient);
    }

    [Fact]
    public async Task OfflineHomeAndDetailsLayoutEditsMergeIndependentlyAndCanBeReset()
    {
        var first = Open();
        var second = Open("b");
        await first.SaveAsync(new(HomeLayout: HomeLayout.Cinematic));
        await second.SaveAsync(new(DetailsLayout: DetailsLayout.Cinematic));
        await first.SyncAsync();
        var restarted = Open("b");
        await restarted.SyncAsync();
        Assert.True(await first.SyncAsync());
        Assert.Equal(new ProfileSettings(HomeLayout: HomeLayout.Cinematic, DetailsLayout: DetailsLayout.Cinematic), first.Current);
        Assert.Equal(first.Current, restarted.Current);

        await first.SaveAsync(new());
        await first.SyncAsync();
        Assert.True(await restarted.SyncAsync());
        Assert.Equal(HomeLayout.Balanced, restarted.Current.HomeLayout);
        Assert.Equal(DetailsLayout.Compact, restarted.Current.DetailsLayout);
    }

    [Fact]
    public async Task TrackEditsMergeSeparatelyWhenDifferentDevicesChangeDifferentLanguages()
    {
        var first = Open();
        var second = Open("b");
        await first.SaveAsync(new(PreferredAudioLanguage: "original", SecondarySubtitleLanguage: "fr", UseForcedSubtitles: false));
        await second.SaveAsync(new(PreferredSubtitleLanguage: "es-419", SecondaryAudioLanguage: "pt-BR"));
        await first.SyncAsync();
        var restarted = Open("b");
        Assert.True(await restarted.SyncAsync());
        Assert.True(await first.SyncAsync());
        Assert.Equal(first.Current, restarted.Current);
        Assert.Equal(new ProfileSettings(PreferredAudioLanguage: "original", PreferredSubtitleLanguage: "es-419",
            SecondaryAudioLanguage: "pt-BR", SecondarySubtitleLanguage: "fr", UseForcedSubtitles: false), server.Saved);
        Assert.False(first.HasPendingChanges);
        Assert.False(restarted.HasPendingChanges);
    }

    [Theory]
    [InlineData("""{"StartFullscreen":true}""", true)]
    [InlineData("""{"StartFullscreen":true,"Ambient":{"Player":false}}""", false)]
    public async Task OlderAllFieldsMarkerDoesNotOverwriteNewerRemotePreferences(string saved, bool player)
    {
        var folder = root.CreateSubdirectory("a");
        await File.WriteAllTextAsync(Path.Combine(folder.FullName, "settings.json"),
            $$"""{"Version":1,"Settings":{{saved}},"Pending":"All"}""");
        var remote = new ProfileSettings(PreferredAudioLanguage: "tr", PreferredSubtitleLanguage: "zh-TW",
            SecondaryAudioLanguage: "ja", SecondarySubtitleLanguage: "en",
            HomeLayout: HomeLayout.Compact, DetailsLayout: DetailsLayout.Cinematic) { Ambient = new(Intensity: 32, Other: false) };
        server.Saved = remote;
        var client = Open();
        await client.SyncAsync();
        Assert.Equal(remote with { StartFullscreen = true, Ambient = remote.Ambient with { Player = player } }, server.Saved);
        Assert.Equal(server.Saved, client.Current);
    }

    [Fact]
    public async Task AnAcknowledgementCannotClearEditsMadeDuringTheRequest()
    {
        var client = Open();
        await client.SaveAsync(new(RotationSeconds: 20));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.BeforeAck = ct =>
        {
            entered.SetResult();
            return resume.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        };
        var sync = client.SyncAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await client.SaveAsync(new(RotationSeconds: 8, ShowContinueWatching: false));
        resume.SetResult();
        await sync;
        Assert.Equal(20, server.Saved!.RotationSeconds);
        Assert.True(client.HasPendingChanges);
        var restarted = Open();
        await restarted.LoadAsync();
        Assert.True(restarted.HasPendingChanges);
        server.BeforeAck = null;
        await restarted.SyncAsync();
        Assert.Equal(client.Current, server.Saved);
        Assert.False(restarted.HasPendingChanges);
    }

    [Fact]
    public async Task SaveFromAnOlderDialogDoesNotUndoAnUnrelatedRemoteChange()
    {
        var client = Open();
        var opened = client.Current;
        server.Saved = new(ShowContinueWatching: false, StartFullscreen: true);
        Assert.True(await client.SyncAsync());
        await client.SaveDraftAsync(opened, opened with { RotationSeconds = 12 });
        await client.SyncAsync();
        Assert.Equal(new ProfileSettings(RotationSeconds: 12, ShowContinueWatching: false, StartFullscreen: true), server.Saved);
    }

    [Fact]
    public async Task ACancelledUploadCanReconcileWithoutEchoingAnAlreadyAppliedWrite()
    {
        using var cancellation = new CancellationTokenSource();
        var client = Open();
        await client.SaveAsync(new(RotateFeatured: false));
        server.BeforeAck = _ => { cancellation.Cancel(); return Task.CompletedTask; };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.SyncAsync(cancellation.Token));
        Assert.True(client.HasPendingChanges);
        Assert.Equal(client.Current, server.Saved);
        var restarted = Open();
        await restarted.SyncAsync();
        Assert.False(restarted.HasPendingChanges);
        Assert.Equal(1, server.Uploads);
    }

    [Fact]
    public async Task LocalOnlyPreviewFilesKeepTheirOverridesOnFirstSync()
    {
        var folder = root.CreateSubdirectory("a");
        await File.WriteAllTextAsync(Path.Combine(folder.FullName, "settings.json"),
            """{"Version":1,"Settings":{"RotationSeconds":12}}""");
        server.Saved = new(Filter: LibraryFilter.Unwatched, StartFullscreen: true);
        var client = Open();
        await client.SyncAsync();
        Assert.Equal(new ProfileSettings(RotationSeconds: 12, StartFullscreen: true, Filter: LibraryFilter.Unwatched), server.Saved);
        Assert.Equal(client.Current, server.Saved);
    }

    [Fact]
    public async Task EpisodeVisibilitySurvivesRestartAndMergesWithAnOfflineRestoreOnAnotherDevice()
    {
        var a = Open();
        var b = Open("b");
        NextUpKey first = new("private-series", 1, 2);
        NextUpKey second = new("other", 2, 7);
        await a.SetNextUpHiddenAsync(first, true);
        var backup = Path.Combine(root.FullName, "prefs.json");
        await a.ExportAsync(backup, a.Current);
        Assert.DoesNotContain("private-series", await File.ReadAllTextAsync(backup));
        a = Open();
        await a.SyncAsync();
        Assert.True(await b.SyncAsync());
        Assert.Equal([first], b.HiddenNextUp);
        await b.SetNextUpHiddenAsync(first, false);
        await a.SetNextUpHiddenAsync(second, true);
        await a.SyncAsync();
        b = Open("b");
        await b.SyncAsync();
        Assert.True(await a.SyncAsync());
        Assert.Equal([second], a.HiddenNextUp);
        Assert.Equal(a.HiddenNextUp, b.HiddenNextUp);
        Assert.False(b.HasPendingChanges);
        Assert.False(await a.SyncAsync());
        Assert.Equal(3, server.Uploads);
    }

    private sealed class Remote : IProfileSettingsRemote
    {
        private IReadOnlyList<NextUpKey> hidden = [];
        public ProfileSettings? Saved { get; set; }
        public int Uploads { get; private set; }
        public Func<CancellationToken, Task>? BeforeAck { get; set; }

        public Task<RemoteProfileSettings> ReadSettingsAsync(int slot, CancellationToken ct)
        {
            Assert.Equal(2, slot);
            return Task.FromResult(new RemoteProfileSettings(Saved) { HiddenNextUp = hidden });
        }

        public async Task PushSettingsAsync(int slot, RemoteProfileSettings basis, ProfileSettingsUpdate update, CancellationToken ct)
        {
            Assert.Equal(2, slot);
            if (BeforeAck != null) await BeforeAck(ct);
            Saved = update.Preferences;
            hidden = update.HiddenNextUp;
            Uploads++;
        }
    }

    public void Dispose() => root.Delete(true);
}

using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;
using Nuvio.Domain.Streams;

namespace Nuvio.Tests.Library;

public sealed partial class NextUpResolverTests
{
    private static readonly DateTimeOffset Today = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
    private static Episode Pilot(DateTimeOffset release) => new("pilot", 1, 1, "First") { Released = release };
    private static LibraryEntry Saved(string id) => new(new(id, "series", id), null, null);

    [Fact]
    public async Task PremiereRequiresOptInAndUsesAnIndependentDismissalWithoutCreatingHistory()
    {
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, new Clock { Now = Today });
        var show = Saved("first");
        var episode = Pilot(Today);
        source.Metadata = _ => [episode];
        Assert.Empty(await resolver.ResolveAsync([show], [], default).ToArrayAsync());
        Assert.Null(resolver.NextRefreshDelay);
        var key = new NextUpKey("first", 1, 0);
        var hidden = NextUpVisibility.Empty.Edit(key, true, true);
        var skipped = Assert.Single(await resolver.ResolveAsync([show], hidden.Hidden, default, showPremieres: true)
            .ToArrayAsync());
        Assert.True(skipped.NextUpHidden);
        Assert.True(skipped.IsPremiere);
        Assert.Null(skipped.NextEpisode);
        Assert.Null(resolver.NextRefreshDelay);
        Assert.Equal(0, source.Requests);
        var restored = hidden.Edit(skipped.Completion!.Key, false, true);
        var visible = Assert.Single(await resolver.ResolveAsync([show], restored.Hidden, default, showPremieres: true)
            .ToArrayAsync());
        Assert.Equal(key, visible.Completion!.Key);
        Assert.Same(episode, visible.NextEpisode);
        Assert.Equal(Today.ToUnixTimeMilliseconds(), visible.ContinueAt);
        Assert.False(visible.CanResume);
        Assert.False(visible.WasWatched);
        Assert.Null(visible.Progress);
        Assert.Null(visible.ProgressFor(episode));
        Assert.Equal(1, source.Requests);
    }

    [Fact]
    public async Task OnlyTheFiftyNewestEligibleSavedShowsConsumeLookups()
    {
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, new Clock { Now = Today });
        source.Metadata = _ => [Pilot(Today)];
        var titles = Enumerable.Range(1, 55).Select(i => new LibraryTitle($"id{i}", "series", $"Series {i}")
            { AddedAt = i, ReleaseInfo = i % 2 == 0 ? "Since 2025–" : null }).ToList();
        titles.AddRange([
            new("film", "movie", "Film") { AddedAt = 60 },
            new("srv1:host:item", "series", "Server") { AddedAt = 70 },
            new("old", "series", "Old") { AddedAt = 80, ReleaseInfo = "2018–2026" },
            new("paused", "series", "Paused") { AddedAt = 90, Status = "ON_HOLD" },
            new("dropped", "series", "Dropped") { AddedAt = 100, Status = "Dropped" },
            new("tmdb:", "series", "Invalid") { AddedAt = 110 },
            titles[^1]
        ]);
        var entries = BrowseLibrary.Project([], [], titles, [new("other", "series", "Discover") { AddedAt = 120 }]);
        var rows = await resolver.ResolveAsync(entries, [new("id55", 1, 0)], default, showPremieres: true).ToArrayAsync();
        Assert.Equal(50, source.Requests);
        Assert.Single(rows, e => e.NextUpHidden);
        Assert.Equal(Enumerable.Range(5, 50).Select(i => $"id{i}").Order(),
            rows.Where(e => !e.NextUpHidden).Select(e => e.Title.ContentId).Order());
    }

    [Fact]
    public async Task PlaybackAliasesSuppressMatchingPremieresButAllowDistinctRemakes()
    {
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, new Clock { Now = Today });
        var session = new PlaybackSession(1, "tt111", "provider1", "Sakamoto Days - Part 2", 1, 1)
            { IsCatalog = true };
        var progress = PlaybackProgress.Capture(session, 12000, 1200000, false, 1)!;
        var orphan = progress with { Session = session with { ParentMetaId = "tt222", VideoId = "kitsu:51011:2" } };
        var entries = BrowseLibrary.Project([], [progress, orphan], [
            new("tt111", "series", session.Title),
            new("mal:63292", "series", "Sakamoto Days: Part 2"),
            new("kitsu:51011", "series", "Different title"),
            new("tt333", "series", session.Title)
        ]);
        source.Metadata = _ => [Pilot(Today)];
        var result = Assert.Single(await resolver.ResolveAsync(entries, [], default, showPremieres: true).ToArrayAsync());
        Assert.Equal("tt333", result.Title.ContentId);
        Assert.Equal(1, source.Requests);
    }

    [Fact]
    public async Task PremiereWindowsAndAirTimeAreRecheckedFromCachedPilotMetadata()
    {
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var clock = new Clock { Now = Today };
        var resolver = new NextUpResolver(catalog, clock);
        var show = Saved("series");
        var pilot = Pilot(Today.AddDays(7).AddMinutes(1));
        source.Metadata = _ => [pilot];
        Task<LibraryEntry[]> Refresh() =>
            resolver.ResolveAsync([show], [], default, showUnairedNextUp: true, showPremieres: true).ToArrayAsync().AsTask();
        Assert.Empty(await Refresh());
        Assert.Equal(TimeSpan.FromSeconds(61), resolver.NextRefreshDelay);
        clock.Now = Today.AddMinutes(1);
        var future = Assert.Single(await Refresh());
        Assert.True(future.IsUpcoming);
        Assert.Equal(0, future.ContinueAt);
        Assert.Equal(TimeSpan.FromHours(6), resolver.NextRefreshDelay);
        Assert.Equal(1, source.Requests);
        clock.Now = pilot.Released!.Value.AddMinutes(-1);
        Assert.True(Assert.Single(await Refresh()).IsUpcoming);
        Assert.Equal(TimeSpan.FromSeconds(61), resolver.NextRefreshDelay);
        clock.Now = pilot.Released.Value;
        var aired = Assert.Single(await Refresh());
        Assert.False(aired.IsUpcoming);
        Assert.Equal(clock.Now.ToUnixTimeMilliseconds(), aired.ContinueAt);
        Assert.Equal(2, source.Requests);
        clock.Now = clock.Now.AddDays(7);
        Assert.Single(await Refresh());
        Assert.Equal(TimeSpan.FromSeconds(1), resolver.NextRefreshDelay);
        clock.Now = clock.Now.AddSeconds(1);
        Assert.Empty(await Refresh());
        Assert.Null(resolver.NextRefreshDelay);
        Assert.Equal(3, source.Requests);
    }

    [Fact]
    public async Task ShowingUnairedPremieresReusesCachedDatesAndRechecksProviderChanges()
    {
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, new Clock { Now = Today });
        var show = Saved("series");
        source.Metadata = _ => [Pilot(Today.AddMinutes(2))];
        Assert.Empty(await resolver.ResolveAsync([show], [], default, showPremieres: true).ToArrayAsync());
        Assert.Equal(TimeSpan.FromSeconds(121), resolver.NextRefreshDelay);
        var upcoming = Assert.Single(await resolver.ResolveAsync([show], [], default, true, showPremieres: true)
            .ToArrayAsync());
        Assert.True(upcoming.IsUpcoming);
        Assert.Equal(1, source.Requests);
        await catalog.ConnectAsync("other");
        Assert.Null(resolver.NextRefreshDelay);
        source.Metadata = _ => [Pilot(Today.AddDays(-1))];
        var aired = Assert.Single(await resolver.ResolveAsync([show], [], default, true, showPremieres: true)
            .ToArrayAsync());
        Assert.False(aired.IsUpcoming);
        Assert.Equal(2, source.Requests);
        Assert.Empty(await resolver.ResolveAsync([aired], [], default).ToArrayAsync());
        Assert.Null(resolver.NextRefreshDelay);
        Assert.Equal(2, source.Requests);
    }

    [Fact]
    public async Task FutureReleaseWakeUpIncludesFilteredNextEpisodesButIgnoresAmbiguousPilots()
    {
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var clock = new Clock { Now = Today };
        var resolver = new NextUpResolver(catalog, clock);
        var pilot = Pilot(Today.AddMinutes(3));
        source.Metadata = id => id == "started"
            ? [Pilot(Today), new Episode("two", 1, 2, "Next") { Released = Today.AddMinutes(2) }]
            : [pilot, pilot with { VideoId = "duplicate" }];
        var entries = new[] { Show("started"), Saved("ambiguous") };
        Assert.Empty(await resolver.ResolveAsync(entries, [], default, showPremieres: true).ToArrayAsync());
        Assert.Equal(TimeSpan.FromSeconds(121), resolver.NextRefreshDelay);
        clock.Now = Today.AddMinutes(2);
        var next = Assert.Single(await resolver.ResolveAsync(entries, [], default, showPremieres: true).ToArrayAsync());
        Assert.False(next.IsPremiere);
        Assert.Equal("two", next.NextEpisode!.VideoId);
        Assert.Null(resolver.NextRefreshDelay);
        Assert.Equal(3, source.Requests);
        await catalog.DisconnectAsync();
        Assert.Null(resolver.NextRefreshDelay);
    }
}

using System.Security.Cryptography;
using System.Text;
using Nuvio.Application.Migration;
using Nuvio.Application.Playback;
using Nuvio.Application.Settings;
using Nuvio.Domain.Migration;
using Nuvio.Domain.Settings;
using Nuvio.Infrastructure.Library;
using Nuvio.Infrastructure.Migration;
using Nuvio.Infrastructure.Playback;
using Nuvio.Infrastructure.Settings;
using Nuvio.Windows.Accounts;

namespace Nuvio.Tests.Migration;

public sealed class ProfileMigrationTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-migration-");
    private readonly MigrationWorkspace files = new(DpapiProtector.Protect, DpapiProtector.Unprotect);
    private ProfileMigration Tool => new(files, new KotlinProfileCodec());
    private string Work => Path.Combine(root.FullName, "work");
    private string Output => Path.Combine(root.FullName, "output");
    private string Guest => Path.Combine(Work, "profile");
    private const string Key = @"  opaque:42\v1=X  ";

    private static string Fixtures()
    {
        for (var path = new DirectoryInfo(AppContext.BaseDirectory); path != null; path = path.Parent)
            if (File.Exists(Path.Combine(path.FullName, "Nuvio.slnx")))
                return Path.Combine(path.FullName, "tests", "Nuvio.Tests", "Migration", "Fixtures");
        throw new DirectoryNotFoundException();
    }

    [Fact]
    public async Task ImportMapsOneSlotWithoutImportingCredentialsOrSchedulingLegacyChanges()
    {
        var preview = await Tool.InspectAsync(Fixtures(), 2);
        Assert.Equal(new MigrationSummary(2, 3, 2, 2, "TITLE_ASC"), preview);
        Assert.Empty(root.GetFileSystemInfos());
        Assert.Equal(preview, await Tool.ImportAsync(Fixtures(), 2, Work));
        Assert.Equal(preview, await Tool.InspectWorkspaceAsync(Work));
        var profile = await files.ReadGuestAsync(Work, 2, default);
        Assert.Equal(LibrarySort.TitleAscending, profile.Settings.Sort);
        var library = await new ProtectedLibraryStore(Guest, DpapiProtector.Protect, DpapiProtector.Unprotect)
            .ReadAsync(2, default);
        Assert.Null(library.Cursor);
        Assert.Empty(library.Pending);
        var series = library.Items["show:42"];
        Assert.Equal("Café 🌍", series.Name);
        Assert.Equal("Drama", Assert.Single(series.Genres));
        Assert.Equal(8.5f, series.ImdbRating);
        Assert.Null(series.AddonBaseUrl);
        var episode = Assert.Single(profile.Progress, p => p.ProgressKey == Key);
        Assert.Equal("source:S3/E4", episode.Session.VideoId);
        Assert.Equal(3, episode.Session.SeasonNumber);
        Assert.Equal(4, episode.Session.EpisodeNumber);
        Assert.Equal(35_000, episode.ResumePosition(0));
        var movie = Assert.Single(profile.Progress, p => p.ProgressKey == "film-2");
        Assert.True(movie.HistoryOnly);
        Assert.Equal(0, movie.ResumePosition(0));
        Assert.Empty(await new JsonPlaybackProgressStore(Guest).ReadAsync(1, default));
        foreach (var file in Directory.GetFiles(Work, "*", SearchOption.AllDirectories))
        {
            var raw = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(file));
            Assert.DoesNotContain("SYNTHETIC-ONLY", raw);
            Assert.DoesNotContain("OTHER-SLOT", raw);
            Assert.DoesNotContain("hidden-fixture", raw);
            Assert.DoesNotContain("fixture-only", raw);
        }
    }

    [Fact]
    public async Task CombinedFixturesRetainTheOriginalQueuesWithoutAddingSearchTextToTheGuest()
    {
        var source = root.CreateSubdirectory("source").FullName;
        foreach (var folder in new[] { Fixtures(), Path.Combine(Fixtures(), "..", "PreferenceFixtures") })
        foreach (var path in Directory.GetFiles(folder, "*.properties"))
            File.Copy(path, Path.Combine(source, Path.GetFileName(path)));

        Assert.Equal(new MigrationSummary(2, 8, 2, 3, "TITLE_ASC"), await Tool.ImportAsync(source, 2, Work));
        var guest = await files.ReadGuestAsync(Work, 2, default);
        var prior = Assert.Single(guest.Progress, p => p.Session.EpisodeNumber == 3);
        Assert.Equal("source:S3/E3", prior.Session.VideoId);
        Assert.True(prior.IsCompleted);
        Assert.Equal(800, prior.Watched?.LastWatchedEpochMs);
        Assert.Equal(35_000, Assert.Single(guest.Progress, p => p.Session.EpisodeNumber == 4).ResumePosition(0));
        var movie = Assert.Single(guest.Progress, p => p.ProgressKey == "film-2");
        Assert.True(movie.HistoryOnly);
        Assert.True(movie.IsCompleted);
        Assert.Equal(1100, movie.Watched?.LastWatchedEpochMs);
        var settings = new ProfileSettingsService(new JsonProfileSettingsStore(Guest));
        await settings.LoadAsync();
        Assert.Equal(new ProfileSettings(Sort: LibrarySort.TitleAscending, ColorTheme: ProfileTheme.ArcticBlue,
            Amoled: true, RecentSearchesEnabled: true, PreferredAudioLanguage: "pt-BR", PreferredSubtitleLanguage: "zh-TW",
            WatchStyle: ContinueWatchingStyle.Wide, WatchOrder: ContinueWatchingOrder.Streaming,
            WatchAction: ContinueWatchingAction.DetailsForUpcoming, PreferFurthestEpisode: false,
            ShowUnairedNextUp: false, UseEpisodeThumbnails: false, BlurNextUp: true, ShowPremieres: false,
            ResumePromptOnLaunch: false, SecondaryAudioLanguage: "tr"), settings.Current);
        Assert.Empty(settings.RecentSearches);
        await settings.SaveAsync(settings.Current with { Sort = LibrarySort.AddedAscending, WatchStyle = ContinueWatchingStyle.Poster });
        Assert.Equal(new MigrationSummary(2, 8, 2, 3, "ADDED_ASC"), await Tool.ExportAsync(Work, Output));
        var second = Path.Combine(root.FullName, "second");
        await Tool.ImportAsync(Output, 2, second);
        Assert.Equal(settings.Current, (await files.ReadGuestAsync(second, 2, default)).Settings);
        var rollback = Path.Combine(root.FullName, "rollback");
        await Tool.RollbackAsync(Work, rollback);
        foreach (var path in Directory.GetFiles(source))
        {
            var original = await File.ReadAllBytesAsync(path);
            var file = Path.GetFileName(path);
            Assert.Equal(original, await File.ReadAllBytesAsync(Path.Combine(rollback, file)));
            if (file is not ("nuvio_continue_watching_preferences.properties" or "nuvio_library_display_settings.properties"))
                Assert.Equal(original, await File.ReadAllBytesAsync(Path.Combine(Output, file)));
        }
    }

    [Fact]
    public async Task OpeningAWorkspaceRejectsAnUnverifiedCopyOrAnAccountCursor()
    {
        await Tool.ImportAsync(Fixtures(), 2, Work);
        var library = new ProtectedLibraryStore(Guest, DpapiProtector.Protect, DpapiProtector.Unprotect);
        await library.EditAsync(2, state => state with { Cursor = 7 }, default);
        await Assert.ThrowsAsync<MigrationException>(() => Tool.InspectWorkspaceAsync(Work));
        await File.WriteAllBytesAsync(Path.Combine(Work, "original.bin"), [0]);
        await Assert.ThrowsAnyAsync<CryptographicException>(() => Tool.InspectWorkspaceAsync(Work));
    }

    [Fact]
    public async Task ExistingTimingAndSortEditsRoundTripWithoutRewritingOtherProperties()
    {
        await Tool.ImportAsync(Fixtures(), 2, Work);
        var settings = new ProfileSettingsService(new JsonProfileSettingsStore(Guest));
        await settings.LoadAsync();
        await settings.SaveAsync(settings.Current with { Sort = LibrarySort.AddedAscending });
        var playback = new PlaybackProgressService(new JsonPlaybackProgressStore(Guest), TimeProvider.System);
        var episode = Assert.Single(await playback.ListAsync(2), row => row.ProgressKey == Key);
        await playback.RecordAsync(episode.Session, 61_000, 180_000);
        var exported = await Tool.ExportAsync(Work, Output);
        Assert.Equal("ADDED_ASC", exported.Sort);
        var roundtrip = Path.Combine(root.FullName, "second");
        await Tool.ImportAsync(Output, 2, roundtrip);
        var current = await files.ReadGuestAsync(roundtrip, 2, default);
        var returned = Assert.Single(current.Progress, p => p.ProgressKey == Key);
        Assert.Equal(61_000, returned.ResumePosition(0));
        Assert.Equal(episode.Session, returned.Session);
        var progress = await File.ReadAllTextAsync(Path.Combine(Output, "nuvio_watch_progress.properties"));
        Assert.Contains(@"watch_progress_1=enc\:dpapi\:v1\:OTHER-SLOT", progress);
        Assert.Contains(@"""deltaCursorEventId""\:702", progress);
        Assert.Contains(@"""dirtyProgressKeys""\:[""film-2""]", progress);
        Assert.Contains("hidden-fixture", progress);
        Assert.Contains(@"""future""\:{""enabled""\:true}", progress);
        Assert.Contains(@"other\ key\=\!=raw\\unchanged", progress);
        const string library = "nuvio_library.properties";
        Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(Fixtures(), library)),
            await File.ReadAllBytesAsync(Path.Combine(Output, library)));
    }

    [Fact]
    public async Task UntouchedExportAndRollbackAfterGuestDamageRecoverAllOriginalBytes()
    {
        await Tool.ImportAsync(Fixtures(), 2, Work);
        await Tool.ExportAsync(Work, Output);
        await File.WriteAllTextAsync(Path.Combine(Guest, "playback-2.json"), "{");
        var restored = Path.Combine(root.FullName, "restored");
        await Tool.RollbackAsync(Work, restored);
        foreach (var original in Directory.GetFiles(Fixtures(), "*.properties"))
        {
            var bytes = await File.ReadAllBytesAsync(original);
            foreach (var copy in new[] { Output, restored })
                Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(copy, Path.GetFileName(original))));
        }
    }

    [Theory]
    [InlineData(@"library_2=enc\:dpapi\:v1\:not-for-import")]
    [InlineData(@"library_2=\u12XZ")]
    [InlineData("library_2={")]
    [InlineData("library_2={\"items\":[],\"items\":[]}")]
    [InlineData("library_2={\"items\":null}")]
    [InlineData("library_1={\"items\":[]}")]
    [InlineData("library_2={\"items\":[{\"id\":\"a\",\"type\":\"movie\",\"name\":\"https://private.invalid\",\"savedAtEpochMs\":5}]}")]
    public async Task MalformedProtectedOrForeignPayloadCannotProduceAWorkspace(string data)
    {
        var source = root.CreateSubdirectory("source");
        await File.WriteAllTextAsync(Path.Combine(source.FullName, "nuvio_library.properties"), data);
        await Assert.ThrowsAsync<MigrationException>(() => Tool.ImportAsync(source.FullName, 2, Work));
        Assert.Single(root.GetFileSystemInfos());
    }

    [Fact]
    public async Task Latin1PhysicalLinesAndEscapedPropertyKeysMatchJava()
    {
        var source = root.CreateSubdirectory("source");
        const string data = "! ignored\r  libr\\ary\\u005f2\t = {\"items\":[\\\r\n\t {\"id\":\"film-1\"," +
            "\"type\":\"movie\",\"name\":\"Café \\\\t B\",\"savedAtEpochMs\":1}]}";
        await File.WriteAllBytesAsync(Path.Combine(source.FullName, "nuvio_library.properties"), Encoding.Latin1.GetBytes(data));
        await File.WriteAllTextAsync(Path.Combine(source.FullName, "nuvio_auth.properties"), "synthetic");
        await Tool.ImportAsync(source.FullName, 2, Work);
        Assert.Equal("Café \t B", Assert.Single((await files.ReadGuestAsync(Work, 2, default)).Titles).Name);
        await Tool.RollbackAsync(Work, Output);
        Assert.Single(Directory.GetFiles(Output));
    }

    [Fact]
    public async Task PendingEditsCannotBeExportedOverAnExistingQueue()
    {
        await Tool.ImportAsync(Fixtures(), 2, Work);
        var playback = new PlaybackProgressService(new JsonPlaybackProgressStore(Guest), TimeProvider.System);
        var movie = Assert.Single(await playback.ListAsync(2), p => p.ProgressKey == "film-2");
        await playback.RecordAsync(movie.Session, 9_000, 170_000);
        await Assert.ThrowsAsync<MigrationException>(() => Tool.ExportAsync(Work, Output));
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public async Task DamagedBackupBlocksBothRollbackAndExport()
    {
        await Tool.ImportAsync(Fixtures(), 2, Work);
        await File.WriteAllBytesAsync(Path.Combine(Work, "original.bin"), [1, 2, 3]);
        await Assert.ThrowsAsync<CryptographicException>(() => Tool.RollbackAsync(Work, Output));
        await Assert.ThrowsAsync<CryptographicException>(() => Tool.ExportAsync(Work, Output));
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public async Task CancellationDuringStagingPublishesNothing()
    {
        using var stop = new CancellationTokenSource();
        var tool = new ProfileMigration(new MigrationWorkspace(data =>
        {
            var protectedData = DpapiProtector.Protect(data);
            stop.Cancel();
            return protectedData;
        }, DpapiProtector.Unprotect), new KotlinProfileCodec());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tool.ImportAsync(Fixtures(), 2, Work, stop.Token));
        Assert.Empty(root.GetFileSystemInfos());
    }

    [Fact]
    public async Task UnsupportedSortSurvivesAnUntouchedTransfer()
    {
        var source = root.CreateSubdirectory("source");
        const string name = "nuvio_library_display_settings.properties";
        const string data = "library_display_settings_payload_2={\"sort_option\":\"RELEASED_ASC\"}";
        await File.WriteAllTextAsync(Path.Combine(source.FullName, name), data);
        Assert.Equal("DEFAULT", (await Tool.ImportAsync(source.FullName, 2, Work)).Sort);
        await Tool.ExportAsync(Work, Output);
        Assert.Equal(data, await File.ReadAllTextAsync(Path.Combine(Output, name)));
    }

    [Fact]
    public async Task AnEditedVideoIdCannotSilentlyChangeIdentities()
    {
        await Tool.ImportAsync(Fixtures(), 2, Work);
        var path = Path.Combine(Guest, "playback-2.json");
        var edited = (await File.ReadAllTextAsync(path)).Replace("source:S3/E4", "different-id", StringComparison.Ordinal);
        await File.WriteAllTextAsync(path, edited);
        await Assert.ThrowsAsync<MigrationException>(() => Tool.ExportAsync(Work, Output));
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public async Task ExistingNestedOrFailedDestinationsNeverOverwriteInput()
    {
        var target = root.CreateSubdirectory("output");
        await Assert.ThrowsAsync<MigrationException>(() => Tool.ImportAsync(Fixtures(), 2, target.FullName));
        var source = root.CreateSubdirectory("input");
        await File.WriteAllTextAsync(Path.Combine(source.FullName, "nuvio_library.properties"), "library_2={}");
        await Assert.ThrowsAsync<MigrationException>(() => Tool.ImportAsync(source.FullName, 2, Path.Combine(source.FullName, "child")));
        var broken = new ProfileMigration(new MigrationWorkspace(
            _ => throw new CryptographicException(), DpapiProtector.Unprotect), new KotlinProfileCodec());
        await Assert.ThrowsAsync<CryptographicException>(() => broken.ImportAsync(source.FullName, 2, Work));
        Assert.Empty(target.GetFileSystemInfos());
        Assert.Single(source.GetFileSystemInfos());
        Assert.False(Directory.Exists(Work));
        Assert.Empty(root.GetDirectories(".nuvio-copy-*"));
    }

    public void Dispose() => root.Delete(recursive: true);
}

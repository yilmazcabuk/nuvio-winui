using System.Reflection;
using Nuvio.Application.Updates;
using Nuvio.Infrastructure.Updates;
using Nuvio.Windows.Updates;
using Nuvio.Application.Accounts;
using Nuvio.Application.Cloud;
using Nuvio.Application.Collections;
using Nuvio.Application.Details;
using Nuvio.Application.Downloads;
using Nuvio.Application.Library;
using Nuvio.Application.Migration;
using Nuvio.Application.Party;
using Nuvio.Application.Playback;
using Nuvio.Application.Player;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Streams;
using Nuvio.Windows.Playback;
using Nuvio.Application.Plugins;
using Nuvio.Application.Servers;
using Nuvio.Application.Settings;
using Nuvio.Application.Streams;
using Nuvio.Application.Tracking;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Collections;
using Nuvio.Domain.Servers;
using Nuvio.Infrastructure.Accounts;
using Nuvio.Infrastructure.Cloud;
using Nuvio.Infrastructure.Downloads;
using Nuvio.Infrastructure.Library;
using Nuvio.Infrastructure.Metadata;
using Nuvio.Infrastructure.Migration;
using Nuvio.Infrastructure.Playback;
using Nuvio.Infrastructure.Plugins;
using Nuvio.Infrastructure.Servers;
using Nuvio.Infrastructure.Settings;
using Nuvio.Infrastructure.Storage;
using Nuvio.Infrastructure.Streams;
using Nuvio.Infrastructure.Tracking;
using Nuvio.Media.Player;
using Nuvio.Media.Alignment;
using Nuvio.Application.Alignment;
using Nuvio.Windows.Accounts;
using Nuvio.Windows.Artwork;
using Nuvio.Windows.Migration;
using Nuvio.Application.Trailers;

namespace Nuvio.Desktop;

internal sealed record ProfileServices(BrowseLibrary Library, ProfileCatalog Catalog,
    SavedLibraryService Saved, ProfileSettingsService Settings, ProfileSyncService? Sync, NextUpResolver NextUp,
    ResumePrompt Prompt, DownloadQueue Downloads, DetailService Details, TrackingService? Tracking,
    EditCollections Collections, ProfilePlugins Plugins, CloudLibrary Cloud, PartyService? Party, ServerService Servers,
    string DirectoryPath, SubtitleAlignment Alignment, TrailerPlayback Trailers, Func<PlaybackSession, PlaybackCoordinator> CreatePlayback,
    Func<PlaybackSession, StreamOption?, PlaybackSubtitles?> CreateSubtitles);

/// <summary>Composition root. The remaining desktop code works with application services.</summary>
internal sealed class DesktopServices : IDisposable
{
    private readonly string root = ProfileRoot();
    private readonly AddonStreamProvider addons = new();
    private readonly ImdbRatings ratings;

    internal static string ProfileRoot()
    {
        var preview = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Nuvio.WinUI", "Preview");
        var testId = Environment.GetEnvironmentVariable("NUVIO_TEST_PROFILE");
        if (testId == null) return preview;
        // A test may select a disposable subfolder, never a path or an existing account directory.
        var sandbox = Guid.TryParseExact(testId, "N", out var id) ? id : Guid.NewGuid();
        return Path.Combine(preview, "Sandboxes", sandbox.ToString("N"));
    }
    private readonly HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 16 * 1024 * 1024
    };

    private readonly HttpClient scriptClient = new(new HttpClientHandler
    {
        UseCookies = false, AllowAutoRedirect = false, UseDefaultCredentials = false, MaxConnectionsPerServer = 6
    }) { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 1024 * 1024 };

    public AccountService Accounts { get; }

    private readonly GitHubUpdates feed;
    public UpdateCenter Updates { get; }
    public string? DiscordDefault { get; }

    public DesktopServices()
    {
        ratings = new(Path.Combine(root, "Ratings"), client, TimeProvider.System);
        Accounts = new(new NativeAccountGateway(client, new DpapiSessionStore(root), allowLegacy: true));
        var metadata = typeof(DesktopServices).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(a => a.Key.StartsWith("Nuvio", StringComparison.Ordinal)).ToDictionary(a => a.Key, a => a.Value);
        var version = metadata["NuvioReleaseVersion"]!;
        feed = new(Path.Combine(root, "Updates"), metadata["NuvioUpdateRepository"]!);
        Updates = new(new UpdateService(feed, version), new DeviceUpdatePreferences(root), version);
        DiscordDefault = metadata.GetValueOrDefault("NuvioDiscordApplicationId");
    }

    public ProfileServices ForAccount(IAccountSession session, UnlockedProfile unlocked) =>
        Create(ProfileDirectory.ForAccount(root, session.IsLegacy ? "legacy:" + session.Server : session.Server,
            session.UserId, unlocked.Profile.Id), unlocked.Profile.ProfileIndex, session.IsLegacy ? null : unlocked);

    public ProfileServices ForGuest(string? catalog) => Create(catalog is null
        ? Path.Combine(root, "Guest")
        : ProfileDirectory.ForAccount(root, "Catalog", "Guest", Path.GetFullPath(catalog)), 1);

    public async Task<ProfileServices> OpenGuestCopyAsync(string workspace, CancellationToken ct)
    {
        var migration = new ProfileMigration(
            new MigrationWorkspace(DpapiProtector.Protect, DpapiProtector.Unprotect, WindowsCopyGuard.VerifyInput),
            new KotlinProfileCodec());
        try
        {
            var copy = await migration.InspectWorkspaceAsync(workspace, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return Create(Path.Combine(workspace, "profile"), copy.Slot, migrated: true);
        }
        catch (Exception error) when (error is System.Security.Cryptography.CryptographicException or
            System.Text.Json.JsonException or NotSupportedException)
        {
            throw new InvalidDataException("Invalid profile copy.", error);
        }
    }

    public static async Task<(string Name, IReadOnlyList<LibraryTitle> Titles)> ReadCatalogAsync(
        string directory, CancellationToken ct)
    {
        var catalog = await new CachedCatalogReader(directory).ReadAsync(ct);
        ct.ThrowIfCancellationRequested();
        CoverSource.AllowCatalogDirectory(directory);
        return (catalog.Name, catalog.Titles);
    }

    public static void ResetCatalog() => CoverSource.AllowCatalogDirectory(null);

    internal static async Task<global::Windows.Media.Editing.MediaClip?> OpenLocalPreviewAsync(
        string source, CancellationToken ct)
    {
        if (!CoverSource.IsLocalVideo(source)) return null;
        var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(source).AsTask(ct);
        return await global::Windows.Media.Editing.MediaClip.CreateFromFileAsync(file).AsTask(ct);
    }

    private ProfileServices Create(string directory, int slot, UnlockedProfile? remote = null, bool migrated = false)
    {
        var playback = new EditPlaybackPreferences(new DpapiPlaybackPreferenceStore(directory));
        var files = new LocalLibraryService(new JsonLocalLibraryStore(directory));
        var clock = TimeProvider.System;
        var history = new JsonHistoryStore(directory);
        var settings = new ProfileSettingsService(new JsonProfileSettingsStore(directory), remote, slot);
        var progress = new PlaybackProgressService(remote == null ? new JsonPlaybackProgressStore(directory) :
            new AccountPlaybackStore(history, clock), clock, settings);
        var cache = new ProtectedCatalogStore(directory, DpapiProtector.Protect, DpapiProtector.Unprotect);
        var catalog = new ProfileCatalog(new StreamDiscoveryService(addons), cache);
        var saved = new SavedLibraryService(
            new ProtectedLibraryStore(directory, DpapiProtector.Protect, DpapiProtector.Unprotect), slot, clock, remote);
        var sync = remote == null ? null : new ProfileSyncService(settings, saved,
            new HistorySyncService(history, slot, remote), new ProfileProviders(remote));
        var prompt = new ResumePrompt(new JsonResumePromptStore(directory), slot);
        var wiki = new WikidataFilmography();
        var personal = new PersonalLibrary(new ProtectedProfileSnapshot<Nuvio.Domain.Library.LibraryPersonalization>(
            directory, "personalLibrary", DpapiProtector.Protect, DpapiProtector.Unprotect));
        return new(new BrowseLibrary(files, progress, slot, personal), catalog, saved, settings, sync, new(catalog, clock), prompt,
            TransferServices.Create(directory, slot, DpapiProtector.Protect, DpapiProtector.Unprotect),
            new DetailService(catalog, new MetadataProvider(addons),
                new ProtectedMetadataStore(directory, DpapiProtector.Protect, DpapiProtector.Unprotect), clock, Random.Shared,
                new ImdbPortraits(), wiki, ratings, wiki),
            migrated ? null : new TrackingService(
                new ProtectedTrackingStore(directory, DpapiProtector.Protect, DpapiProtector.Unprotect),
                new TrackingRemote(client, clock), slot, clock),
            new EditCollections(new ProtectedProfileSnapshot<CollectionBook>(directory, "collections",
                DpapiProtector.Protect, DpapiProtector.Unprotect)),
            new ProfilePlugins(new ProtectedProfileSnapshot<PluginRepository[]>(directory, "plugins",
                DpapiProtector.Protect, DpapiProtector.Unprotect), new ScriptRuntime(scriptClient)),
            CloudServices.Create(directory, slot, DpapiProtector.Protect, DpapiProtector.Unprotect),
            remote?.CreateParty(clock, () => new Nuvio.Windows.Party.PartyAudio()),
            new ServerService(new ProtectedProfileSnapshot<ServerState>(directory, "servers",
                DpapiProtector.Protect, DpapiProtector.Unprotect), new ServerProvider(), slot, clock),
            directory, AlignmentServices.Create(directory), new TrailerPlayback(new FlyleafPlayerFactory(muted: true)),
            session => new PlaybackCoordinator(progress, new FlyleafPlayerFactory(settings.Current.TrackLanguages(),
                textCaptions: true, preferences: new PlaybackPreferences(playback, session)),
                settings.Current.ResumePromptOnLaunch ? prompt : null),
            (session, stream) => PlaybackSubtitles.ForSession(catalog, addons,
                () => new AddonSubtitleFiles(directory, client), session, stream, settings.Current.TrackLanguages()));
    }

    public void Dispose()
    {
        feed.Dispose();
        scriptClient.Dispose();
        addons.Dispose();
        client.Dispose();
    }
}

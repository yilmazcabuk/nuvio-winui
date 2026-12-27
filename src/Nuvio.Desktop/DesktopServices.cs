using Nuvio.Application.Accounts;
using Nuvio.Application.Library;
using Nuvio.Application.Playback;
using Nuvio.Application.Settings;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Infrastructure.Accounts;
using Nuvio.Infrastructure.Library;
using Nuvio.Infrastructure.Playback;
using Nuvio.Infrastructure.Settings;
using Nuvio.Infrastructure.Storage;
using Nuvio.Infrastructure.Streams;
using Nuvio.Media.Player;
using Nuvio.Windows.Accounts;
using Nuvio.Windows.Artwork;

namespace Nuvio.Desktop;

internal sealed record ProfileServices(BrowseLibrary Library, ProfileCatalog Catalog,
    SavedLibraryService Saved, ProfileSettingsService Settings, Func<PlaybackCoordinator> CreatePlayback);

/// <summary>Composition root. The remaining desktop code works with application services.</summary>
internal sealed class DesktopServices : IDisposable
{
    private readonly string root = ProfileRoot();
    private readonly AddonStreamProvider addons = new();

    private static string ProfileRoot()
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

    public AccountService Accounts { get; }

    public DesktopServices() => Accounts = new(new NativeAccountGateway(client, new DpapiSessionStore(root)));

    public ProfileServices ForAccount(IAccountSession session, UnlockedProfile unlocked) =>
        Create(ProfileDirectory.ForAccount(root, session.Server, session.UserId, unlocked.Profile.Id),
            unlocked.Profile.ProfileIndex, unlocked);

    public ProfileServices ForGuest(string? catalog) => Create(catalog is null
        ? Path.Combine(root, "Guest")
        : ProfileDirectory.ForAccount(root, "Catalog", "Guest", Path.GetFullPath(catalog)), 1);

    public static async Task<(string Name, IReadOnlyList<LibraryTitle> Titles)> ReadCatalogAsync(
        string directory, CancellationToken ct)
    {
        var catalog = await new CachedCatalogReader(directory).ReadAsync(ct);
        ct.ThrowIfCancellationRequested();
        CoverSource.AllowCatalogDirectory(directory);
        return (catalog.Name, catalog.Titles);
    }

    public static void ResetCatalog() => CoverSource.AllowCatalogDirectory(null);

    private ProfileServices Create(string directory, int slot, ILibraryRemote? remote = null)
    {
        var files = new LocalLibraryService(new JsonLocalLibraryStore(directory));
        var progress = new PlaybackProgressService(new JsonPlaybackProgressStore(directory), TimeProvider.System);
        var cache = new ProtectedCatalogStore(directory, DpapiProtector.Protect, DpapiProtector.Unprotect);
        var catalog = new ProfileCatalog(new StreamDiscoveryService(addons), cache);
        var saved = new ProtectedLibraryStore(directory, DpapiProtector.Protect, DpapiProtector.Unprotect);
        var settings = new ProfileSettingsService(new JsonProfileSettingsStore(directory));
        return new(new BrowseLibrary(files, progress, slot), catalog,
            new SavedLibraryService(saved, slot, TimeProvider.System, remote), settings,
            () => new PlaybackCoordinator(progress, new MpvPlayerFactory()));
    }

    public void Dispose()
    {
        addons.Dispose();
        client.Dispose();
    }
}

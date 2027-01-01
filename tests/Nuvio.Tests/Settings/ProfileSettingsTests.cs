using Nuvio.Application.Settings;
using Nuvio.Domain.Settings;
using Nuvio.Infrastructure.Settings;
using Nuvio.Infrastructure.Storage;

namespace Nuvio.Tests.Settings;

public sealed class ProfileSettingsTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-settings-");
    private readonly ProfileSettings custom = new(false, 20, false, true,
        LibrarySort.TitleAscending, LibraryFilter.Unwatched);

    private ProfileSettingsService Open(string id, string user = "user", string server = "one") =>
        new(new JsonProfileSettingsStore(ProfileDirectory.ForAccount(root.FullName, server, user, id)));

    [Fact]
    public async Task SavedOverridesStayWithTheOriginalProfileAcrossRestarts()
    {
        var first = Open("alice");
        await first.LoadAsync();
        Assert.Equal(new ProfileSettings(), first.Current);
        Assert.True(first.Current.CanRotate(true));
        Assert.False(first.Current.CanRotate(false));
        Assert.Equal(8, first.Current.RotationSeconds);
        Assert.True(first.Current.ShowContinueWatching);
        Assert.False(first.Current.StartFullscreen);
        Assert.Empty(root.GetFileSystemInfos());
        await first.SaveAsync(custom);
        Assert.False(first.Current.CanRotate(true));
        var restarted = Open("alice");
        await restarted.LoadAsync();
        Assert.Equal(custom, restarted.Current);
        foreach (var other in new[] { Open("bob"), Open("alice", "other"), Open("alice", server: "two") })
        {
            await other.LoadAsync();
            Assert.Equal(new ProfileSettings(), other.Current);
        }
        await restarted.SaveAsync(new());
        await first.LoadAsync();
        Assert.Equal(new ProfileSettings(), first.Current);
    }

    [Fact]
    public async Task EveryChoiceSurvivesSerialization()
    {
        var settings = Open("alice");
        foreach (var sort in Enum.GetValues<LibrarySort>())
        foreach (var filter in Enum.GetValues<LibraryFilter>())
        foreach (var seconds in ProfileSettings.RotationIntervals)
        {
            var value = custom with { Sort = sort, Filter = filter, RotationSeconds = seconds };
            await settings.SaveAsync(value);
            var restored = Open("alice");
            await restored.LoadAsync();
            Assert.Equal(value, restored.Current);
        }
    }

    [Fact]
    public async Task InvalidOrCancelledEditsLeaveTheLastGoodSnapshotInPlace()
    {
        var settings = Open("alice");
        await settings.SaveAsync(custom);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => settings.SaveAsync(custom with { RotationSeconds = 0 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => settings.SaveAsync(custom with { Sort = (LibrarySort)50 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => settings.SaveAsync(custom with { Filter = (LibraryFilter)50 }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => settings.SaveAsync(new(), new CancellationToken(true)));
        Assert.Equal(custom, settings.Current);
        var restored = Open("alice");
        await restored.LoadAsync();
        Assert.Equal(custom, restored.Current);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"Version":2,"Settings":{}}""")]
    [InlineData("""{"Version":1,"Settings":{"RotationSeconds":-1}}""")]
    [InlineData("""{"Version":1,"Settings":{"Ambient":null}}""")]
    [InlineData("""{"Version":1,"Settings":{"Ambient":{"Intensity":101}}}""")]
    [InlineData("""{"Version":1,"Settings":{"Filter":"invalid"}}""")]
    [InlineData("""{"Version":1,"Settings":{"Sort":42}}""")]
    public async Task InvalidFilesAreNotSilentlyOverwritten(string text)
    {
        var path = Path.Combine(root.FullName, "settings.json");
        await File.WriteAllTextAsync(path, text);
        var settings = new ProfileSettingsService(new JsonProfileSettingsStore(root.FullName));
        await Assert.ThrowsAsync<InvalidDataException>(() => settings.LoadAsync());
        Assert.Equal(new ProfileSettings(), settings.Current);
        Assert.Equal(text, await File.ReadAllTextAsync(path));
        await settings.SaveAsync(custom);
        await settings.LoadAsync();
        Assert.Equal(custom, settings.Current);
    }

    [Fact]
    public async Task PartialSettingsInheritDefaults()
    {
        await File.WriteAllTextAsync(Path.Combine(root.FullName, "settings.json"),
            """{"Version":1,"Settings":{"RotateFeatured":false}}""");
        var settings = new ProfileSettingsService(new JsonProfileSettingsStore(root.FullName));
        await settings.LoadAsync();
        Assert.Equal(new ProfileSettings(RotateFeatured: false), settings.Current);
    }

    [Fact]
    public async Task FailedPublishLeavesNoPartialFileOrLiveChange()
    {
        root.CreateSubdirectory("settings.json");
        var settings = new ProfileSettingsService(new JsonProfileSettingsStore(root.FullName));
        var error = await Record.ExceptionAsync(() => settings.SaveAsync(custom));
        Assert.True(error is IOException or UnauthorizedAccessException);
        Assert.Equal(new ProfileSettings(), settings.Current);
        Assert.Empty(root.GetFiles());
    }

    [Fact]
    public async Task AnEditDuringRestoreWinsOverTheOlderSnapshot()
    {
        var store = new DelayedRestore();
        var settings = new ProfileSettingsService(store);
        var load = settings.LoadAsync();
        var update = settings.SaveAsync(custom);
        Assert.False(update.IsCompleted);
        store.Snapshot.SetResult(new(new()));
        await Task.WhenAll(load, update);
        Assert.Equal(custom, store.Written);
        Assert.Equal(custom, settings.Current);
    }

    private sealed class DelayedRestore : IProfileSettingsStore
    {
        public TaskCompletionSource<ProfileSettingsState?> Snapshot { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ProfileSettings? Written { get; private set; }
        public Task<ProfileSettingsState?> ReadAsync(CancellationToken ct) => Snapshot.Task.WaitAsync(ct);
        public Task<ProfileSettings> ReadImportAsync(string path, ProfileSettings defaults, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task ExportAsync(string path, ProfileSettings value, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task WriteAsync(ProfileSettingsState value, CancellationToken ct)
        {
            Written = value.Value;
            return Task.CompletedTask;
        }
    }

    public void Dispose() => root.Delete(true);
}

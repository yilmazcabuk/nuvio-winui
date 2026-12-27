using System.Text;
using Nuvio.Application.Migration;
using Nuvio.Application.Settings;
using Nuvio.Domain.Migration;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;
using Nuvio.Infrastructure.Migration;
using Nuvio.Infrastructure.Settings;
using Nuvio.Windows.Accounts;
using Nuvio.Windows.Migration;

namespace Nuvio.Tests.Migration;

public sealed class PreferenceMigrationTests : IDisposable
{
    private const string Watching = "nuvio_continue_watching_preferences.properties";
    private const string Key = "continue_watching_preferences_3";
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-guest-preferences-");
    private readonly MigrationWorkspace files = new(DpapiProtector.Protect, DpapiProtector.Unprotect, WindowsCopyGuard.VerifyInput);
    private readonly KotlinDataProtection protection = new();
    private ProfileMigration Tool => new(files, new KotlinProfileCodec(protection));
    private string Source => root.CreateSubdirectory("source").FullName;
    private string Work => Path.Combine(root.FullName, "work");
    private string Guest => Path.Combine(Work, "profile");
    private string Output => Path.Combine(root.FullName, "output");

    private async Task<ProfileSettingsService> ImportAsync()
    {
        await Tool.ImportAsync(Source, 3, Work);
        var service = new ProfileSettingsService(new JsonProfileSettingsStore(Guest));
        await service.LoadAsync();
        return service;
    }

    private async Task VerifyReturnAsync(ProfileSettings value)
    {
        var returned = Path.Combine(root.FullName, "returned");
        await Tool.ImportAsync(Output, 3, returned);
        Assert.Equal(value, (await files.ReadGuestAsync(returned, 3, default)).Settings);
        var rollback = Path.Combine(root.FullName, "original");
        await Tool.RollbackAsync(Work, rollback);
        foreach (var path in Directory.GetFiles(Source))
            Assert.Equal(await File.ReadAllBytesAsync(path),
                await File.ReadAllBytesAsync(Path.Combine(rollback, Path.GetFileName(path))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WatchingPreferencesRoundTripWithoutReinterpretingDismissals(bool encrypted)
    {
        const string payload = """
            {"version":8,"style":"Poster","sort_mode":"STREAMING_STYLE","click_action":"DETAILS_FOR_UPCOMING","isVisible":false,"upNextFromFurthestEpisode":false,"show_unaired_next_up":false,"use_episode_thumbnails_in_cw":false,"dismissedNextUpKeys":["series|3|5","series","series"],"future":{"flag":true}}
            """;
        const string prefix = @"enc\:dpapi\:v1\:";
        var value = encrypted ? prefix + Convert.ToBase64String(protection.Protect(Encoding.UTF8.GetBytes(payload))) : payload;
        const string previous = "continue_watching_preferences_1={\"opaque\":\"other-slot\"}\r\n" +
            "continue_watching_preferences_3={\"style\":\"Card\"}\r\n";
        var input = previous + "continue_watching_preferences_\\u0033=" + value;
        await File.WriteAllTextAsync(Path.Combine(Source, Watching), input);
        var settings = await ImportAsync();
        Assert.Equal(new ProfileSettings(ShowContinueWatching: false, WatchStyle: ContinueWatchingStyle.Poster,
            WatchOrder: ContinueWatchingOrder.Streaming, WatchAction: ContinueWatchingAction.DetailsForUpcoming,
            PreferFurthestEpisode: false, ShowUnairedNextUp: false, UseEpisodeThumbnails: false), settings.Current);
        Assert.DoesNotContain("series", await File.ReadAllTextAsync(Path.Combine(Guest, "settings.json")));
        var requested = new ProfileSettings(WatchStyle: ContinueWatchingStyle.Wide, WatchOrder: ContinueWatchingOrder.SplitUpcoming,
            WatchAction: ContinueWatchingAction.Details);
        await settings.SaveAsync(requested);
        await Tool.ExportAsync(Work, Output);
        var file = await File.ReadAllTextAsync(Path.Combine(Output, Watching));
        Assert.StartsWith(previous + Key + "=", file);
        var result = file[(previous.Length + Key.Length + 1)..];
        if (encrypted)
        {
            Assert.StartsWith(prefix, result);
            Assert.DoesNotContain("series", result);
            result = Encoding.UTF8.GetString(protection.Unprotect(Convert.FromBase64String(result[prefix.Length..].Replace(@"\=", "="))));
        }
        else result = result.Replace(@"\:", ":");
        Assert.Contains("\"version\":8", result);
        Assert.Contains("\"sort_mode\":\"SPLIT_UPCOMING\"", result);
        Assert.Contains("\"click_action\":\"DETAILS\"", result);
        Assert.Contains("\"style\":\"Wide\"", result);
        Assert.Contains("\"dismissedNextUpKeys\":[\"series|3|5\",\"series\",\"series\"]", result);
        Assert.Contains("\"future\":{\"flag\":true}", result);
        await VerifyReturnAsync(requested);
    }

    [Fact]
    public async Task EditingOneFieldPreservesUnknownTokensWithoutAddingMissingFields()
    {
        const string input = Key + "={\"style\":\"TABLE\",\"sort_mode\":\"FUTURE\",\"click_action\":\"CUSTOM\"}";
        await File.WriteAllTextAsync(Path.Combine(Source, Watching), input);
        var settings = await ImportAsync();
        Assert.Equal(new(), settings.Current);
        var unchanged = Path.Combine(root.FullName, "unchanged");
        await Tool.ExportAsync(Work, unchanged);
        Assert.Equal(input, await File.ReadAllTextAsync(Path.Combine(unchanged, Watching)));
        await settings.SaveAsync(settings.Current with { ShowContinueWatching = false });
        await Tool.ExportAsync(Work, Output);
        var returned = await File.ReadAllTextAsync(Path.Combine(Output, Watching));
        Assert.Equal(input[..^1] + ",\"isVisible\":false}", returned.Replace(@"\:", ":"));
    }

    [Theory]
    [InlineData("""{"isVisible":"false"}""")]
    [InlineData("""{"use_episode_thumbnails_in_cw":null}""")]
    [InlineData("""{"style":"Card","style":"Wide"}""")]
    [InlineData("""{"click_action":5}""")]
    public async Task InvalidWatchingValuesCannotProduceAGuest(string value)
    {
        await File.WriteAllTextAsync(Path.Combine(Source, Watching), Key + "=" + value);
        await Assert.ThrowsAsync<MigrationException>(() => Tool.ImportAsync(Source, 3, Work));
        Assert.False(Directory.Exists(Work));
    }

    [Fact]
    public async Task AWorkspaceWithQueuedNextUpChangesCannotBeOpenedAsAGuest()
    {
        await File.WriteAllTextAsync(Path.Combine(Source, Watching), Key + "={}");
        await ImportAsync();
        await new JsonProfileSettingsStore(Guest).WriteAsync(new ProfileSettingsState(new())
        {
            NextUp = new NextUpVisibility([], [new NextUpKey("series", 1, 3)])
        }, default);
        await Assert.ThrowsAsync<MigrationException>(() => Tool.InspectWorkspaceAsync(Work));
    }

    public void Dispose() => root.Delete(recursive: true);
}

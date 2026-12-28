using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Application.Streams;
using Nuvio.Domain.Playback;
using Nuvio.Infrastructure.Streams;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    private async Task CheckAddonSubtitlesAsync(MediaFixture media, Func<Button, Task> invoke, Action<bool, string> check)
    {
        using var source = new SubtitleFixture();
        using var provider = new AddonStreamProvider(source);
        using var client = new HttpClient(source, disposeHandler: false);
        var catalog = new ProfileCatalog(new StreamDiscoveryService(provider), source);
        await catalog.InstallAsync("https://captions.test/manifest.json");
        var session = new PlaybackSession(1, "tt1", "tt1:1:3", "Show", 1, 3) { IsCatalog = true };
        await using var subtitles = AddonSubtitles = PlaybackSubtitles.ForSession(catalog, provider,
            () => new AddonSubtitleFiles(Path.GetTempPath(), client), session, null, new("default", "tr"));
        var strings = UiStrings.Current;
        Button[] Rows() => PanelRows.Children.OfType<Button>().ToArray();
        Task Click(LabelKey key) => invoke(Rows().Single(button => AutomationProperties.GetName(button) == strings[key]));
        async Task Ready()
        {
            for (int i = 0; i < 100 && _operation != null; i++) await Task.Delay(20);
        }

        OpenTracks(Subtitles, TrackKind.Primary);
        await Click(LabelKey.SettingsPlaybackAddonSubtitleStartupAll);
        await Ready();
        check(AutomationProperties.GetName(Rows()[2]) == $"{UiStrings.LanguageName("tr")} (2)" && source.Downloads == 0,
            "Add-on languages honor profile order without downloading tracks");
        await invoke(Rows()[2]);
        await invoke(Rows()[1]);
        await Ready();
        check(PanelRows.Children.OfType<TextBlock>().Any(label => label.Text == strings[LabelKey.UpdatesDownloadFailed])
            && media.LoadedSubtitle == null, "An unavailable add-on track offers recovery");
        await Click(LabelKey.ActionRetry);
        await Ready();
        check(!MenuOpen && media.LoadedSubtitle is { Secondary: false } first && first.Path.EndsWith(".tr.srt") &&
            File.Exists(first.Path), "Retry loads the selected add-on release on the primary line");

        OpenTracks(Subtitles, TrackKind.Secondary);
        await Click(LabelKey.SettingsPlaybackAddonSubtitleStartupAll);
        await Ready();
        await invoke(Rows()[3]);
        await Ready();
        check(MenuOpen && _trackKind == TrackKind.Secondary && media.LoadedSubtitle is { Secondary: true } second &&
            second.Path.EndsWith(".en.srt") && File.Exists(second.Path) && source.Searches == 1,
            "The second line reuses results and loads its own add-on subtitle");

        await Click(LabelKey.SettingsPlaybackAddonSubtitleStartupAll);
        await Click(LabelKey.ActionRefresh);
        await Click(LabelKey.WindowsBackToTracks);
        check(source.RefreshToken.IsCancellationRequested && _trackRows != null && _operation == null,
            "Returning to tracks cancels the pending add-on refresh");
        CloseMenu();
        AddonSubtitles = null;
    }

    private sealed class SubtitleFixture : HttpMessageHandler, IProfileCatalogStore
    {
        public int Downloads { get; private set; }
        public int Searches { get; private set; }
        public CancellationToken RefreshToken { get; private set; }
        public Task<SavedCatalog?> ReadAsync(CancellationToken ct) => Task.FromResult<SavedCatalog?>(null);
        public Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct) => Task.CompletedTask;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath);
            if (path == "/manifest.json") return Ok("""{"resources":["subtitles"],"types":["series"]}""");
            if (path == "/subtitles/series/tt1:1:3.json")
            {
                if (++Searches > 1)
                {
                    RefreshToken = ct;
                    return WaitForCancellationAsync(ct);
                }
                return Ok("""
                    {"subtitles":[{"lang":"eng","url":"https://captions.test/en"},
                      {"lang":"tur","url":"https://captions.test/release1"},
                      {"lang":"tur","url":"https://captions.test/release2"}]}
                    """);
            }
            if (++Downloads == 1) return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.BadGateway));
            return Ok("1\n00:00:00,000 --> 00:00:01,000\nTest\n");

            static Task<HttpResponseMessage> Ok(string body) =>
                Task.FromResult(new HttpResponseMessage { Content = new StringContent(body) });
            static async Task<HttpResponseMessage> WaitForCancellationAsync(CancellationToken token)
            {
                await Task.Delay(Timeout.Infinite, token);
                throw new InvalidOperationException();
            }
        }
    }
}

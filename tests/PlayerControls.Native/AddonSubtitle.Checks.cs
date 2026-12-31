using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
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
        Task Click(string id) => invoke(SubtitleControl<Button>(id));
        static async Task WaitFor(Func<bool> ready, string state)
        {
            for (int i = 0; i < 100 && !ready(); i++) await Task.Delay(20);
            if (!ready()) throw new TimeoutException($"Waiting for {state}");
        }

        ShowSubtitles(Subtitles, new RoutedEventArgs());
        UpdateLayout();
        await Click("SubtitleAddons");
        await WaitFor(() => HasSubtitleControl("SubtitleLanguage-tr"), "add-on languages");
        var turkish = SubtitleControl<Button>("SubtitleLanguage-tr");
        var english = SubtitleControl<Button>("SubtitleLanguage-en");
        DesignGallery.CheckHovers(SubtitleCard, "Subtitle providers and languages", check);
        check(AutomationProperties.GetName(turkish) == $"{UiStrings.LanguageName("tr")} (25)" &&
            turkish.TransformToVisual(this).TransformPoint(new()).Y < english.TransformToVisual(this).TransformPoint(new()).Y &&
            source.Downloads == 0,
            "Add-on languages honor profile order without downloading tracks");
        await invoke(turkish);
        var firstRelease = SubtitleControl<Button>("SubtitleRelease1");
        DesignGallery.CheckHovers(SubtitleCard, "Subtitle releases", check);
        var body = (ScrollViewer)_subtitleMenu!.FindName("Body");
        check(HasSubtitleControl("SubtitleRelease24") && !HasSubtitleControl("SubtitleRelease25") &&
            !HasSubtitleControl("SubtitleMore") && body.ScrollableHeight > 0,
            "Only the first page of releases is created initially, without a paging button");
        var focus = FocusManager.GetFocusedElement(XamlRoot);
        body.ChangeView(null, body.ScrollableHeight, null, disableAnimation: true);
        await WaitFor(() => HasSubtitleControl("SubtitleRelease25"), "automatic subtitle pagination");
        check(SubtitleControl<Button>("SubtitleRelease1") == firstRelease && body.VerticalOffset > 0 &&
            ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), focus) && source.Searches == 1,
            "Scrolling appends releases without moving focus, replacing rows or querying providers again");

        await Click("SubtitleBack");
        SubtitleControl<TextBox>("SubtitleSearch").Text = "edition 25";
        await WaitFor(() => !HasSubtitleControl("SubtitleLanguage-en"), "filtered languages");
        await Click("SubtitleLanguage-tr");
        check(HasSubtitleControl("SubtitleRelease25") && !HasSubtitleControl("SubtitleRelease1") &&
            !HasSubtitleControl("SubtitleMore") && source.Downloads == 0,
            "Search finds releases beyond the first page and preserves their original numbers");
        await Click("SubtitleRelease25");
        await WaitFor(() => HasSubtitleControl("SubtitleRetry"), "download recovery");
        DesignGallery.CheckHover(SubtitleControl<Button>("SubtitleRetry"), "Retry subtitle download", check);
        check(SubtitleControl<TextBlock>("SubtitleStatus").Text == strings[LabelKey.UpdatesDownloadFailed] &&
            media.LoadedSubtitle == null, "An unavailable add-on track offers recovery");
        var decoder = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        media.ConfirmPrimary = _ => decoder.Task;
        await Click("SubtitleRetry");
        await WaitFor(() => SubtitleControl<TextBlock>("SubtitleStatus").Text == strings[LabelKey.WindowsSubtitleOpening],
            "pending primary track");
        check(MenuOpen && !HasSubtitleControl("SubtitleRetry") && media.LoadedSubtitle == null,
            "The panel waits for the decoder after a successful download");
        decoder.SetResult(false);
        await WaitFor(() => HasSubtitleControl("SubtitleRetry"), "decoder recovery");
        check(MenuOpen && SubtitleControl<TextBlock>("SubtitleStatus").Text == strings[LabelKey.WindowsSubtitleOpenFailed] &&
            media.LoadedSubtitle == null, "Decoder rejection preserves the current subtitles and offers another attempt");
        media.ConfirmPrimary = null;
        await Click("SubtitleRetry");
        await WaitFor(() => !MenuOpen, "primary subtitle download");
        check(media.LoadedSubtitle is { Secondary: false } first && first.Path.EndsWith(".tr.srt") &&
            File.Exists(first.Path) && source.LastDownload == "/release25",
            "Retry loads the selected add-on release on the primary line");

        ShowSubtitles(Subtitles, new RoutedEventArgs());
        UpdateLayout();
        await Click("SubtitleSecondary");
        await Click("SubtitleAddons");
        await WaitFor(() => HasSubtitleControl("SubtitleLanguage-en"), "cached languages");
        await Click("SubtitleLanguage-en");
        await WaitFor(() => HasSubtitleControl("SubtitleOff"), "secondary subtitle download");
        check(MenuOpen && SubtitleControl<ChoiceButton>("SubtitleSecondary").Selected &&
            media.LoadedSubtitle is { Secondary: true } second &&
            second.Path.EndsWith(".en.srt") && File.Exists(second.Path) && source.Searches == 1,
            "The second line reuses results and loads its own add-on subtitle");

        await Click("SubtitleAddons");
        await Click("SubtitleRefresh");
        await WaitFor(() => source.RefreshToken.CanBeCanceled, "pending refresh");
        await Click("SubtitleTracks");
        check(source.RefreshToken.IsCancellationRequested && HasSubtitleControl("SubtitleOff") &&
            SubtitleControl<ChoiceButton>("SubtitleTracks").Selected,
            "Returning to tracks cancels the pending add-on refresh");
        await Click("SubtitlePrimary");
        var delayed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken selection = default;
        media.ConfirmPrimary = ct => { selection = ct; return delayed.Task; };
        await Click("SubtitleOff");
        await Click("SubtitleSecondary");
        delayed.SetResult(true);
        await Task.Delay(40);
        check(selection.IsCancellationRequested && MenuOpen && SubtitleControl<ChoiceButton>("SubtitleSecondary").Selected,
            "Late confirmation cannot dismiss a different layer");
        media.ConfirmPrimary = null;
        CloseMenu();
        AddonSubtitles = null;
    }

    private sealed class SubtitleFixture : HttpMessageHandler, IProfileCatalogStore
    {
        public int Downloads { get; private set; }
        public string? LastDownload { get; private set; }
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
                var releases = Enumerable.Range(1, 25).Select(i =>
                    $$"""{"lang":"tur","label":"Edition {{i}}","url":"https://captions.test/release{{i}}"}""");
                return Ok($$"""
                    {"subtitles":[{"lang":"eng","url":"https://captions.test/en"},{{string.Join(",", releases)}}]}
                    """);
            }
            LastDownload = path;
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

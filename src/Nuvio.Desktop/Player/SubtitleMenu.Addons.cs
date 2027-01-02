using System.Globalization;
using Microsoft.UI.Xaml;
using Nuvio.Application.Localization;
using Nuvio.Application.Streams;

namespace Nuvio.Desktop.Player;

public sealed partial class SubtitleMenu
{
    private sealed record LanguageGroup(string Code, string Name, SubtitleChoice[] Items);
    private CancellationTokenSource? request;
    private LanguageGroup[]? results;
    private LanguageGroup? releases;
    private SubtitleChoice? download;
    private bool lookupFailed;
    private bool downloadFailed;
    private readonly ScrollPaging? paging;
    private Action? appendPage;

    internal void CancelRequest()
    {
        request?.Cancel();
        request = null;
        appendPage = null;
        opening = false;
        retryPrimary = null;
    }

    private void RefreshAddons(object sender, RoutedEventArgs args) => LoadAddons(refresh: true);

    private async void LoadAddons(bool refresh = false)
    {
        if (addons == null) return;
        CancelRequest();
        results = null;
        releases = null;
        lookupFailed = false;
        RenderList();
        using var current = request = new CancellationTokenSource();
        try
        {
            var found = await addons.LoadAsync(current.Token, refresh);
            if (current.IsCancellationRequested) return;
            var device = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            var preferred = addons.Languages.SubtitleTargets(device).Append(device).ToList();
            results = found.Choices.GroupBy(choice => choice.Track.Language, StringComparer.OrdinalIgnoreCase)
                .Select(group => new LanguageGroup(group.Key, UiStrings.LanguageName(group.Key), group.ToArray()))
                .OrderBy(group => preferred.IndexOf(group.Code) is >= 0 and var rank ? rank : int.MaxValue)
                .ThenBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            lookupFailed = found.Failed;
            RenderList();
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        finally { if (request == current) request = null; }
    }

    private void RenderAddons()
    {
        appendPage = null;
        if (download != null)
        {
            ShowStatus(downloadFailed ? LabelKey.UpdatesDownloadFailed : retryPrimary != null ? LabelKey.WindowsSubtitleOpenFailed
                : opening ? LabelKey.WindowsSubtitleOpening : LabelKey.PlayerExternalDownloadingSubtitles);
            Retry.Visibility = Visible(downloadFailed || retryPrimary != null);
            return;
        }
        if (results == null)
        {
            ShowStatus(LabelKey.StreamsLoadingSubtitles);
            return;
        }

        Refresh.Visibility = Visible(!lookupFailed);
        Retry.Visibility = Visible(lookupFailed);
        if (lookupFailed && results.Length == 0)
        {
            ShowStatus(LabelKey.ComposeSearchEmptyFailedTitle);
            return;
        }

        var query = Query;
        bool LanguageMatches(LanguageGroup group) => query.Length == 0 || Matches($"{group.Name} {group.Code}", query);
        if (releases is { } group)
        {
            var choices = group.Items.Select((choice, index) => (choice, number: index + 1))
                .Where(item => LanguageMatches(group) || Matches(Release(item.choice), query)).ToArray();
            Pages(choices.Length, i =>
            {
                var (choice, number) = choices[i];
                AddRow($"SubtitleRelease{number}", group.Code, $"{group.Name} · {number}", Release(choice),
                    () => Download(choice), actionGlyph: "\uE896");
            });
            return;
        }

        var languages = results.Where(group => LanguageMatches(group) ||
            group.Items.Any(choice => Matches(Release(choice), query))).ToArray();
        Pages(languages.Length, i =>
        {
            var language = languages[i];
            var items = language.Items;
            var id = $"SubtitleLanguage-{language.Code}";
            if (items.Length == 1)
                AddRow(id, language.Code, language.Name, Release(items[0]),
                    () => Download(items[0]), actionGlyph: "\uE896");
            else
                AddRow(id, language.Code, $"{language.Name} ({items.Length})", string.Join(" · ",
                    items.Select(item => item.Provider).Distinct().Take(3)), () =>
                    {
                        releases = language;
                        RenderList();
                        Back.Focus(FocusState.Programmatic);
                        revealPage(Browser, true);
                    }, actionGlyph: "\uE76C");
        });
    }

    private static string Release(SubtitleChoice choice) => string.IsNullOrWhiteSpace(choice.Track.Label)
        ? choice.Provider : $"{choice.Provider} · {choice.Track.Label}";

    // One language can have hundreds of releases. Realize only a page of native buttons at a time.
    private void Pages(int count, Action<int> add)
    {
        if (count == 0) ShowStatus(LabelKey.ComposePlayerNoSubtitlesFound);
        int next = 0;
        Append();

        void Append()
        {
            appendPage = null;
            int end = Math.Min(next + 24, count);
            for (; next < end; next++) add(next);
            if (next == count) return;
            appendPage = Append;
            paging?.Check();
        }
    }

    private void RetryClicked(object sender, RoutedEventArgs args)
    {
        if (download != null) Download(download);
        else if (retryPrimary != null) OpenPrimary(retryPrimary);
        else LoadAddons(refresh: true);
    }

    private void EndDownload()
    {
        CancelRequest();
        download = null;
        downloadFailed = false;
    }

    private async void Download(SubtitleChoice choice)
    {
        if (addons == null) return;
        EndDownload();
        download = choice;
        RenderList();
        Back.Focus(FocusState.Programmatic);
        using var current = request = new CancellationTokenSource();
        try
        {
            var path = await addons.DownloadAsync(choice, current.Token);
            if (current.IsCancellationRequested) return;
            LoadFile(path, secondary);
            if (secondary)
            {
                ShowTracks();
                TracksTab.Focus(FocusState.Programmatic);
            }
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (StreamDiscoveryException)
        {
            if (current.IsCancellationRequested) return;
            downloadFailed = true;
            RenderList();
        }
        finally { if (request == current) request = null; }
    }
}

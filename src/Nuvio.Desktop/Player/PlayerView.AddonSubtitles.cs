using System.Globalization;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Application.Streams;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    internal PlaybackSubtitles? AddonSubtitles { get; set; }

    private async void OpenAddonSubtitles(object sender, TrackKind kind, bool refresh = false)
    {
        if (AddonSubtitles == null || _detached) return;
        var strings = UiStrings.Current;
        OpenMenu(strings[LabelKey.SettingsPlaybackAddonSubtitleStartupAll], sender);
        Row(strings[LabelKey.WindowsBackToTracks], () => OpenTracks(sender, kind));
        var status = Label(strings[LabelKey.StreamsLoadingSubtitles]);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        using var request = _operation = new CancellationTokenSource();
        try
        {
            var result = await AddonSubtitles.LoadAsync(request.Token, refresh);
            if (_detached || request.IsCancellationRequested) return;
            if (result.Choices.Count == 0)
                status.Text = strings[result.Failed ? LabelKey.ComposeSearchEmptyFailedTitle : LabelKey.ComposePlayerNoSubtitlesFound];
            else PanelRows.Children.Remove(status);
            Row(strings[result.Failed ? LabelKey.ActionRetry : LabelKey.ActionRefresh],
                () => OpenAddonSubtitles(sender, kind, refresh: true));

            var device = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            var preferred = AddonSubtitles.Languages.SubtitleTargets(device).Append(device).ToList();
            var groups = result.Choices.GroupBy(choice => choice.Track.Language, StringComparer.OrdinalIgnoreCase)
                .Select(group => (Name: UiStrings.LanguageName(group.Key), Rank: preferred.IndexOf(group.Key), Items: group.ToArray()))
                .OrderBy(group => group.Rank < 0 ? int.MaxValue : group.Rank)
                .ThenBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            void Languages() => OpenAddonSubtitles(sender, kind);
            SubtitlePages(groups.Length, index =>
            {
                var (name, _, items) = groups[index];
                if (items.Length == 1)
                    Row(name, () => LoadAddonSubtitle(sender, kind, items[0], Languages), detail: Release(items[0]));
                else
                    Row($"{name} ({items.Length})", () => Releases(name, items));
            });

            void Releases(string name, SubtitleChoice[] items)
            {
                OpenMenu(name);
                Row(strings[LabelKey.ActionBack], Languages);
                SubtitlePages(items.Length, index =>
                {
                    var choice = items[index];
                    Row($"{name} · {index + 1}", () => LoadAddonSubtitle(sender, kind, choice,
                        () => Releases(name, items)), detail: Release(choice));
                });
            }
        }
        catch (OperationCanceledException) { }
        finally { if (_operation == request) _operation = null; }

        static string Release(SubtitleChoice choice) => string.IsNullOrWhiteSpace(choice.Track.Label)
            ? choice.Provider : $"{choice.Provider} · {choice.Track.Label}";
    }

    // A single language can have hundreds of releases. Only create visible pages of WinUI buttons.
    private void SubtitlePages(int count, Action<int> add)
    {
        int next = 0;
        Append();
        void Append()
        {
            var end = Math.Min(next + 24, count);
            for (; next < end; next++) add(next);
            if (next == count) return;
            Button? more = null;
            more = Row(UiStrings.Current[LabelKey.WindowsLoadMore], () =>
            {
                PanelRows.Children.Remove(more!);
                var first = PanelRows.Children.Count;
                Append();
                ((Button)PanelRows.Children[first]).Focus(Microsoft.UI.Xaml.FocusState.Keyboard);
            });
        }
    }

    private async void LoadAddonSubtitle(object sender, TrackKind kind, SubtitleChoice choice, Action back)
    {
        if (AddonSubtitles == null || _controls == null || _detached) return;
        var strings = UiStrings.Current;
        OpenMenu(UiStrings.LanguageName(choice.Track.Language));
        Row(strings[LabelKey.ActionBack], back);
        var status = Label(strings[LabelKey.PlayerExternalDownloadingSubtitles]);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        using var request = _operation = new CancellationTokenSource();
        try
        {
            var path = await AddonSubtitles.DownloadAsync(choice, request.Token);
            if (_detached || request.IsCancellationRequested) return;
            bool secondary = kind == TrackKind.Secondary;
            _controls.LoadSubtitle(path, secondary);
            if (secondary) OpenTracks(sender, kind);
            else CloseMenu();
        }
        catch (OperationCanceledException) { }
        catch (StreamDiscoveryException)
        {
            if (_detached || request.IsCancellationRequested) return;
            status.Text = strings[LabelKey.UpdatesDownloadFailed];
            Row(strings[LabelKey.ActionRetry], () => LoadAddonSubtitle(sender, kind, choice, back));
        }
        finally { if (_operation == request) _operation = null; }
    }
}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Localization;
using Nuvio.Application.Player;
using Nuvio.Application.Player.Controls;
using Nuvio.Application.Streams;
using Nuvio.Domain.Playback;

namespace Nuvio.Desktop.Player;

public sealed partial class SubtitleMenu : UserControl
{
    private static UiStrings Labels => UiStrings.Current;
    private readonly IPlaybackControls controls;
    private readonly PlaybackSubtitles? addons;
    private readonly Action close;
    private readonly Action<bool>? pick;
    private readonly Func<bool, UserControl> appearance;
    private readonly Func<bool, UserControl> timing;
    private readonly Action<FrameworkElement, bool> revealPage;
    private readonly PlaybackMenu<PlaybackTrack> tracks = new();
    private bool secondary;
    private bool online;
    private bool pickerError;
    private bool opening;
    private Func<CancellationToken, Task<bool>>? retryPrimary;
    private int? primaryId;
    private int? secondaryId;
    private bool failed;
    private enum EditorKind { Appearance, Timing }
    private EditorKind? editor;
    private bool compact;
    private string Query => Search.Text.Trim();

    internal SubtitleMenu(IPlaybackControls controls, PlaybackSubtitles? addons, Action close,
        Action<bool>? pick, Func<bool, UserControl> appearance, Func<bool, UserControl> timing,
        Action<FrameworkElement, bool> revealPage)
    {
        this.controls = controls;
        this.addons = addons;
        this.close = close;
        this.pick = pick;
        this.appearance = appearance;
        this.timing = timing;
        this.revealPage = revealPage;
        InitializeComponent();
        SearchField.TrackFocus(Search, FocusHalo, Magnifier);
        if (addons != null) paging = new(Body, horizontal: false, () => appendPage?.Invoke());
        AddonsTab.Visibility = Visible(addons != null);
        TracksTab.Visibility = Visible(addons != null);
        LocalHeading.Visibility = Visible(addons == null);
        RefreshTracks(force: true);
    }

    private static Brush Brush(string name) => (Brush)App.Current.Resources[name];
    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
    internal void FocusClose(FocusState focus) => CloseButton.Focus(focus);
    private void Dismiss(object sender, RoutedEventArgs args) => close();

    internal void Adapt(double width, double availableHeight)
    {
        // Leave space for at least two complete choices even with larger Windows text.
        bool shortView = availableHeight < 460 * DesktopMotion.SystemSettings.TextScaleFactor;
        FileLabel.Visibility = Visible(!shortView && width >= 380 * DesktopMotion.SystemSettings.TextScaleFactor);
        if (shortView == compact) return;
        compact = shortView;
        Header.Margin = compact ? new(12, 4, 8, 2) : new(12, 10, 10, 8);
        ArrangeTools();
        if (!compact)
        {
            Scrollable.Children.Remove(Filters);
            Pinned.Child = Filters;
        }
        else
        {
            Pinned.Child = null;
            Scrollable.Children.Insert(0, Filters);
        }
    }

    private void ArrangeTools()
    {
        bool show = editor == null && download == null;
        CompactTools.Visibility = Visible(show && compact);
        Footer.Visibility = Visible(show && !compact);
        AutomationProperties.SetAutomationId(compact ? CompactTiming : Timing, "SubtitleTiming");
        AutomationProperties.SetAutomationId(compact ? CompactAppearance : Appearance, "SubtitleAppearance");
    }

    private void PickFile(object sender, RoutedEventArgs args)
    {
        ShowTracks();
        pick?.Invoke(secondary);
    }

    internal void ReportPickerError()
    {
        pickerError = true;
        UpdateHint();
    }

    private void ChangeLayer(object sender, RoutedEventArgs args)
    {
        if (secondary == ReferenceEquals(sender, Secondary)) return;
        secondary = !secondary;
        pickerError = false;
        if (download != null) EndDownload();
        else if (!online) CancelRequest();
        RefreshTracks(force: true);
        if (editor != null) ShowEditor();
        revealPage(editor == null ? Browser : Editor, secondary);
    }

    private void OpenEditor(object sender, RoutedEventArgs args)
    {
        var button = (Button)sender;
        editor = button == Appearance || button == CompactAppearance ? EditorKind.Appearance : EditorKind.Timing;
        var focus = button.FocusState == FocusState.Keyboard ? FocusState.Keyboard : FocusState.Programmatic;
        CancelRequest();
        ShowEditor();
        Back.Focus(focus);
        revealPage(Editor, true);
    }

    private void ShowEditor()
    {
        var style = editor == EditorKind.Appearance;
        Heading.Text = Labels[style ? LabelKey.WindowsSubtitleAppearance : LabelKey.WindowsSubtitleTimingShort];
        Back.Visibility = Editor.Visibility = Visibility.Visible;
        Browser.Visibility = Sources.Visibility = AddFile.Visibility = Visibility.Collapsed;
        ArrangeTools();
        Editor.Child = style ? appearance(secondary) : timing(secondary);
        Body.ChangeView(null, 0, null, true);
    }

    private void GoBack(object sender, RoutedEventArgs args)
    {
        var focus = Back.FocusState == FocusState.Keyboard ? FocusState.Keyboard : FocusState.Programmatic;
        if (editor is { } previous)
        {
            editor = null;
            Editor.Child = null;
            Editor.Visibility = Visibility.Collapsed;
            Browser.Visibility = Visibility.Visible;
            if (online && results == null) LoadAddons();
            else RenderList();
            var style = previous == EditorKind.Appearance;
            var target = compact ? (style ? CompactAppearance : CompactTiming) : (style ? Appearance : Timing);
            target.Focus(focus);
        }
        else
        {
            if (download != null) EndDownload();
            else releases = null;
            RenderList();
            (releases != null ? Back : AddonsTab).Focus(focus);
        }
        revealPage(Browser, false);
    }

    private void ChangeSource(object sender, RoutedEventArgs args)
    {
        var wasOnline = online;
        if (ReferenceEquals(sender, TracksTab)) ShowTracks();
        else if (!online || releases != null)
        {
            online = true;
            releases = null;
            Search.Text = "";
            LoadAddons();
        }
        if (online != wasOnline) revealPage(Browser, online);
    }

    private void ShowTracks()
    {
        CancelRequest();
        online = false;
        releases = null;
        download = null;
        pickerError = false;
        Search.Text = "";
        RenderList();
    }

    internal void RefreshTracks(bool force = false)
    {
        var retained = tracks.Rows.Count;
        var change = tracks.Update(controls.SubtitleTracks);
        var selectionChanged = primaryId != controls.SubtitleId || secondaryId != controls.SecondarySubtitleId;
        var failureChanged = failed != controls.SecondarySubtitleFailed;
        if (!force && !selectionChanged && !failureChanged && change == MenuChange.None) return;
        primaryId = controls.SubtitleId;
        secondaryId = controls.SecondarySubtitleId;
        failed = controls.SecondarySubtitleFailed;
        UpdateLayer(Primary, PrimaryName, PrimaryMark, primaryId, !secondary, LabelKey.WindowsPrimarySubtitles);
        UpdateLayer(Secondary, SecondaryName, SecondaryMark, secondaryId, secondary, LabelKey.WindowsSecondSubtitles);
        if (editor != null) return;
        if (force || change == MenuChange.Replace && !online)
            RenderList(resetScroll: force);
        else if (!online)
        {
            if (failureChanged || change == MenuChange.Append) UpdateHint();
            if (change == MenuChange.Append)
            {
                UpdateTrackCount();
                RenderTracks(retained);
            }
            else if (selectionChanged) MarkSelection();
        }
    }

    private void UpdateLayer(ChoiceButton button, TextBlock name, Border marker, int? id, bool active, LabelKey key)
    {
        var track = tracks.Rows.FirstOrDefault(t => t.Id == id);
        name.Text = track == null ? Labels[LabelKey.ComposeActionOff] : TrackName(track);
        button.SetSelection(active, $"{Labels[key]} · {name.Text}");
        button.Background = Brush(active ? "SelectionTint" : "Surface");
        marker.Visibility = Visible(active);
        ToolTipService.SetToolTip(button, track?.Label ?? name.Text);
    }

    private void FilterChanged(object sender, TextChangedEventArgs args)
    {
        if (editor != null || download != null) return;
        if (Query.Length == 0) Browser.MinHeight = 0;
        else if (Browser.MinHeight == 0) Browser.MinHeight = Math.Max(0, Body.ViewportHeight - (compact ? Filters.ActualHeight : 0));
        if (online) RenderList();
        else
        {
            Body.ChangeView(null, 0, null, true);
            FilterTracks();
        }
    }

    private void RenderList(bool resetScroll = true)
    {
        if (resetScroll) Body.ChangeView(null, 0, null, true);
        bool nested = releases != null || download != null;
        Heading.Text = releases?.Name ?? Labels[LabelKey.ComposePlayerSubtitles];
        Back.Visibility = Visible(nested);
        Sources.Visibility = Visible(download == null);
        ArrangeTools();
        AddFile.Visibility = Visible(pick != null && download == null);
        UpdateTrackCount();
        AddonsTab.SetSelection(online, Labels[LabelKey.SettingsPlaybackAddonSubtitleStartupAll]);
        TracksMark.Visibility = Visible(!online && addons != null);
        AddonsMark.Visibility = Visible(online);
        TracksTab.Foreground = Brush(online ? "SecondaryText" : "PrimaryText");
        AddonsTab.Foreground = Brush(online ? "PrimaryText" : "SecondaryText");
        Refresh.Visibility = Visible(online);
        Rows.Children.Clear();
        Status.Visibility = Retry.Visibility = Visibility.Collapsed;
        UpdateHint();
        if (online) RenderAddons();
        else RenderTracks();
    }

    private void UpdateTrackCount()
    {
        var count = secondary ? tracks.Rows.Count(t => t.SupportsSecondLine) : tracks.Rows.Count;
        LocalHeading.Text = TracksLabel.Text = $"{Labels[LabelKey.WindowsSubtitleTracksShort]} ({count})";
        TracksTab.SetSelection(!online, TracksLabel.Text);
        SearchBox.Visibility = Visible(online || count >= 5 || Query.Length != 0);
    }

    private void UpdateHint()
    {
        if (!online) Retry.Visibility = Visible(retryPrimary != null);
        var hint = online ? "" : pickerError ? Labels[LabelKey.WindowsPickerError]
            : opening ? Labels[LabelKey.WindowsSubtitleOpening]
            : retryPrimary != null ? Labels[LabelKey.WindowsSubtitleOpenFailed]
            : !secondary ? "" : failed ? Labels[LabelKey.WindowsSecondSubtitleFailed]
            : addons == null && (tracks.Rows.Count == 0 || tracks.Rows.Any(t => !t.SupportsSecondLine))
                ? Labels[LabelKey.WindowsSecondSubtitleLocal] : "";
        if (Hint.Text == hint) return;
        Hint.Text = hint;
        Hint.Visibility = Visible(hint.Length > 0);
        if (failed || pickerError || retryPrimary != null) Hint.StartBringIntoView();
    }

    private void ShowStatus(LabelKey key)
    {
        Status.Text = Labels[key];
        Status.Visibility = Visibility.Visible;
    }

    private static string TrackName(PlaybackTrack track) => ContentLanguage.Normalize(track.Language) is { } code
        ? UiStrings.LanguageName(code) : track.Label;

    private void RenderTracks(int start = 0)
    {
        if (start == 0) AddRow("SubtitleOff", null, Labels[LabelKey.ComposeActionOff], "", () => Choose(null));
        for (int i = start; i < tracks.Rows.Count; i++)
        {
            var track = tracks.Rows[i];
            if (secondary && !track.SupportsSecondLine) continue;
            var code = ContentLanguage.Normalize(track.Language);
            var name = TrackName(track);
            var detail = Labels[track.IsExternal ? LabelKey.WindowsExternalFile : LabelKey.WindowsSubtitleEmbedded];
            if (track.IsForced) detail += $" · {Labels[LabelKey.WindowsSubtitleForced]}";
            if (!string.IsNullOrWhiteSpace(track.Label) && !name.Equals(track.Label, StringComparison.CurrentCultureIgnoreCase))
                detail += $" · {track.Label}";
            AddRow($"{(secondary ? "Secondary" : "Primary")}Track{track.Id}", code, name, detail,
                () => Choose(track.Id), track);
        }
        MarkSelection();
        FilterTracks();
    }

    private void FilterTracks()
    {
        // Preserve localized labels, focus and native peers across TextChanged callbacks.
        var query = Query;
        bool found = false;
        foreach (var button in Rows.Children.OfType<ChoiceButton>())
        {
            var row = (TrackRow)button.Tag;
            bool show = query.Length == 0 || row.Id.HasValue && Matches(row.Keywords, query);
            button.Visibility = Visible(show);
            found |= show && row.Id.HasValue;
        }
        if (!found && (query.Length != 0 || Hint.Text.Length == 0)) ShowStatus(LabelKey.ComposePlayerNoSubtitlesFound);
        else Status.Visibility = Visibility.Collapsed;
    }

    private static bool Matches(string text, string query) =>
        text.Contains(query, StringComparison.CurrentCultureIgnoreCase);

    private void Choose(int? id)
    {
        if (!secondary) OpenPrimary(ct => controls.SelectPrimarySubtitleAsync(id, ct));
        else
        {
            controls.SelectSubtitle(id, secondary: true);
            if (id == null) close();
        }
    }

    internal void LoadFile(string path, bool second)
    {
        if (second) controls.LoadSubtitle(path, secondary: true);
        else OpenPrimary(ct => controls.LoadPrimarySubtitleAsync(path, ct));
    }

    private async void OpenPrimary(Func<CancellationToken, Task<bool>> apply)
    {
        CancelRequest();
        using var current = request = new CancellationTokenSource();
        pickerError = false;
        opening = true;
        if (online) RenderAddons();
        else UpdateHint();
        try
        {
            bool applied = await apply(current.Token);
            if (current.IsCancellationRequested) return;
            opening = false;
            if (applied) close();
            else
            {
                retryPrimary = apply;
                if (online) RenderAddons();
                else UpdateHint();
            }
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        finally { if (request == current) request = null; }
    }
}

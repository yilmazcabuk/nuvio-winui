using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;
using Nuvio.Application.Player;
using Nuvio.Application.Player.Controls;
using Nuvio.Desktop.Alignment;
using global::Windows.UI;
using Nuvio.Application.Localization;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    private enum TrackKind { Audio, Primary, Secondary }
    private TrackKind _trackKind;
    private PlaybackMenu<PlaybackTrack> _tracks = new();
    private StackPanel? _trackRows;
    private TextBlock? _secondLineStatus;
    private double _captionScale = 1;
    private bool _topCaptions;
    private bool _shade = true;

    private void ShowAudio(object sender, RoutedEventArgs args) => OpenTracks(sender, TrackKind.Audio);
    private void ShowSubtitles(object sender, RoutedEventArgs args) => OpenTracks(sender, TrackKind.Primary);

    private void OpenTracks(object sender, TrackKind kind)
    {
        if (_controls == null) return;
        bool audio = kind == TrackKind.Audio;
        bool secondary = kind == TrackKind.Secondary;
        var title = kind switch
        {
            TrackKind.Audio => LabelKey.ComposePlayerAudio,
            TrackKind.Secondary => LabelKey.WindowsSecondSubtitles,
            _ => LabelKey.ComposePlayerSubtitles
        };
        OpenMenu(UiStrings.Current[title], sender);
        _trackKind = kind;
        _tracks = new();
        if (!audio)
        {
            Row(UiStrings.Current[secondary ? LabelKey.WindowsPrimarySubtitles : LabelKey.WindowsSecondSubtitles],
                () => OpenTracks(sender, secondary ? TrackKind.Primary : TrackKind.Secondary));
            Row(UiStrings.Current[LabelKey.SettingsAppearanceTitle], () => ShowAppearance(sender, kind));
            if (AddonSubtitles != null)
                Row(UiStrings.Current[LabelKey.SettingsPlaybackAddonSubtitleStartupAll],
                    () => OpenAddonSubtitles(sender, kind));
        }
        if (secondary)
        {
            _secondLineStatus = Label("");
            AutomationProperties.SetLiveSetting(_secondLineStatus, AutomationLiveSetting.Polite);
        }
        if (_window != null)
            Row(UiStrings.Current[audio ? LabelKey.WindowsAddAudioFile : LabelKey.WindowsAddSubtitleFile],
                () => PickTrack(audio, secondary));
        if (kind == TrackKind.Primary && _alignment != null)
            Row(UiStrings.Current[LabelKey.WindowsSubtitleTiming], OpenAlignment);
        else
            AddDelay(audio ? _controls.AudioDelay : secondary ? _controls.SecondarySubtitleDelay : _controls.SubtitleDelay,
                audio ? _controls.SetAudioDelay : value => _controls.SetSubtitleDelay(value, secondary));
        Label(UiStrings.Current[audio ? LabelKey.ComposePlayerAudioTracks : LabelKey.WindowsSubtitleTracks], true);
        _trackRows = new StackPanel { Spacing = 4 };
        PanelRows.Children.Add(_trackRows);
        RefreshTrackList();
    }

    private void RefreshTrackList()
    {
        if (_trackRows == null || _controls == null) return;
        bool audio = _trackKind == TrackKind.Audio;
        bool secondary = _trackKind == TrackKind.Secondary;
        int? selection = audio ? _controls.AudioId : secondary ? _controls.SecondarySubtitleId : _controls.SubtitleId;
        var items = audio ? _controls.AudioTracks : _controls.SubtitleTracks;
        if (secondary && _secondLineStatus != null)
        {
            var limited = items.Count == 0 || items.Any(track => !track.SupportsSecondLine);
            if (limited) items = items.Where(track => track.SupportsSecondLine).ToArray();
            var failed = _controls.SecondarySubtitleFailed;
            var status = failed ? UiStrings.Current[LabelKey.WindowsSecondSubtitleFailed]
                : limited && AddonSubtitles == null ? UiStrings.Current[LabelKey.WindowsSecondSubtitleLocal] : "";
            Show(_secondLineStatus, status.Length > 0);
            if (_secondLineStatus.Text != status)
            {
                _secondLineStatus.Text = status;
                if (failed) _secondLineStatus.StartBringIntoView();
            }
        }
        var change = _tracks.Update(items, selection);
        if (change == MenuChange.None && _trackRows.Children.Count != 0) return;
        bool reset = change != MenuChange.Append;
        if (reset) _trackRows.Children.Clear();
        if (!audio && reset) Row(UiStrings.Current[LabelKey.ComposeActionOff], () => Complete(() => _controls.SelectSubtitle(null, secondary)),
            !selection.HasValue, _trackRows);
        if (audio && items.Count == 0)
            _trackRows.Children.Add(new TextBlock { Text = UiStrings.Current[LabelKey.ComposePlayerNoAudioTracksAvailable], Margin = new Thickness(10) });
        for (int i = _trackRows.Children.Count - (audio ? 0 : 1); i < _tracks.Rows.Count; i++)
        {
            var track = _tracks.Rows[i];
            var detail = track.IsExternal ? UiStrings.Current[LabelKey.WindowsExternalFile] : track.Language;
            var button = Row(track.Label, () =>
            {
                // The second layer loads asynchronously. Keep its menu open to show success or the recovery hint.
                if (!secondary) CloseMenu();
                if (audio) _controls.SelectAudio(track.Id);
                else _controls.SelectSubtitle(track.Id, secondary);
            }, selection == track.Id, _trackRows, detail);
            AutomationProperties.SetAutomationId(button, $"{_trackKind}Track{track.Id}");
        }
    }

    private async void PickTrack(bool audio, bool secondary)
    {
        if (_controls == null || _window == null || _operation != null) return;
        using var request = _operation = new CancellationTokenSource();
        try
        {
            var picker = new FileOpenPicker(_window.Id)
            {
                Title = UiStrings.Current[audio ? LabelKey.WindowsOpenAudioTrack : LabelKey.WindowsOpenSubtitles]
            };
            string[] extensions = audio ? [".aac", ".ac3", ".dts", ".eac3", ".flac", ".m4a", ".mka", ".mp3", ".ogg", ".opus", ".wav"]
                : [".srt", ".vtt", ".ass", ".ssa"];
            foreach (var extension in extensions) picker.FileTypeFilter.Add(extension);
            var selected = await picker.PickSingleFileAsync().AsTask(request.Token);
            if (selected == null || _detached || request.IsCancellationRequested) return;
            if (audio) _controls.LoadAudio(selected.Path);
            else _controls.LoadSubtitle(selected.Path, secondary);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException)
        {
            if (!_detached && !request.IsCancellationRequested) Label(UiStrings.Current[LabelKey.WindowsPickerError]);
        }
        finally
        {
            if (_operation == request) _operation = null;
        }
    }

    private void OpenAlignment()
    {
        if (_alignment == null || _controls == null) return;
        _trackRows = null;
        PanelCard.Visibility = Visibility.Collapsed;
        var panel = new AlignmentPanel(_player, _controls, _alignment, _speechMonitor != null);
        panel.MonitoringChanged += MonitorSpeech;
        panel.CloseRequested += CloseMenu;
        AlignmentHost.Content = panel;
        AlignmentHost.Visibility = Visibility.Visible;
    }

    // WinUI's RTL text renderer can put the sign after a number even inside a Unicode isolate.
    private static string NumericText(string value) => UiStrings.Current.IsRightToLeft ? $"\u200e{value}\u200e" : value;

    private void AddDelay(TimeSpan initial, Action<TimeSpan> setDelay)
    {
        var delay = initial;
        string CurrentDelay()
        {
            var number = delay.TotalMilliseconds.ToString("+0;-0;0", System.Globalization.CultureInfo.InvariantCulture);
            return UiStrings.Current.Format(LabelKey.WindowsDelay, NumericText(number));
        }
        var value = Label(CurrentDelay(), true);
        AutomationProperties.SetLiveSetting(value, AutomationLiveSetting.Polite);
        var options = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new(10, 0, 0, 0) };
        PanelRows.Children.Add(options);
        foreach (var step in new[] { -100, 0, 100 })
        {
            var button = Row(step == 0 ? UiStrings.Current[LabelKey.ComposePlayerReset] : $"{step:+0;-0} ms", () =>
            {
                delay = step == 0 ? TimeSpan.Zero : TimeSpan.FromMilliseconds(Math.Clamp(delay.TotalMilliseconds + step, -60000, 60000));
                value.Text = CurrentDelay();
                setDelay(delay);
            }, container: options);
            if (step != 0) button.FlowDirection = FlowDirection.LeftToRight;
            button.Padding = new(8, 6, 8, 6);
        }
    }

    private void ShowAppearance(object sender, TrackKind kind)
    {
        OpenMenu(UiStrings.Current[LabelKey.WindowsSubtitleAppearance], sender);
        var layer = kind == TrackKind.Secondary ? SecondaryCaption : PrimaryCaption;
        Row(UiStrings.Current[LabelKey.WindowsBackToTracks], () => OpenTracks(sender, kind));
        Label(UiStrings.Current[LabelKey.SubtitleFont], true);
        var fonts = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(fonts, UiStrings.Current[LabelKey.SubtitleFont]);
        FontFamily[] families = [(FontFamily)Microsoft.UI.Xaml.Application.Current.Resources["StrongFace"],
            new("Segoe UI"), new("Arial"), new("Georgia"), new("Consolas")];
        foreach (var family in families) fonts.Items.Add(family.Source.Split('#')[^1]);
        fonts.SelectedIndex = Array.FindIndex(families, f => f.Source == layer.FontFamily.Source);
        fonts.SelectionChanged += (_, _) =>
        {
            if (fonts.SelectedIndex < 0) return;
            layer.FontFamily = families[fonts.SelectedIndex];
            if (layer == PrimaryCaption) ApplyPrimaryStyle();
        };
        PanelRows.Children.Add(fonts);
        Label(UiStrings.Current[LabelKey.SettingsPlaybackSubtitleTextColor], true);
        var colors = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(colors, UiStrings.Current[LabelKey.SettingsPlaybackSubtitleTextColor]);
        (LabelKey Label, Color Color)[] choices =
        [
            (LabelKey.ThemeWhite, Colors.White),
            (LabelKey.ThemeGold, ColorHelper.FromArgb(255, 255, 207, 100)),
            (LabelKey.WindowsCyan, Colors.Cyan),
            (LabelKey.WindowsYellow, Colors.Yellow),
            (LabelKey.WindowsGreen, Colors.Lime)
        ];
        foreach (var choice in choices) colors.Items.Add(UiStrings.Current[choice.Label]);
        colors.SelectedIndex = Array.FindIndex(choices, choice => choice.Color == ((SolidColorBrush)layer.Foreground).Color);
        colors.SelectionChanged += (_, _) =>
        {
            if (colors.SelectedIndex >= 0) layer.Foreground = new SolidColorBrush(choices[colors.SelectedIndex].Color);
        };
        PanelRows.Children.Add(colors);
        var size = Label(UiStrings.Current.Format(LabelKey.WindowsBothLayers, NumericText($"{_captionScale:P0}")), true);
        var slider = new Slider { Minimum = .6, Maximum = 1.8, StepFrequency = .1, Value = _captionScale };
        AutomationProperties.SetName(slider, UiStrings.Current[LabelKey.SettingsPlaybackSubtitleSize]);
        slider.ValueChanged += (_, args) =>
        {
            _captionScale = args.NewValue;
            size.Text = UiStrings.Current.Format(LabelKey.WindowsBothLayers, NumericText($"{_captionScale:P0}"));
            ResizeCaptions();
            ApplyPrimaryStyle();
        };
        PanelRows.Children.Add(slider);
        Option(UiStrings.Current[LabelKey.WindowsDarkBackground], _shade, on =>
        {
            _shade = on;
            SecondaryLine.Background = PrimaryLine.Background =
                new SolidColorBrush(on ? ColorHelper.FromArgb(173, 0, 0, 0) : Colors.Transparent);
        });
        Option(UiStrings.Current[LabelKey.WindowsPlaceAtTop], _topCaptions, top =>
        {
            _topCaptions = top;
            Captions.VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            PositionCaptions();
        });
    }

    private void ResizeCaptions()
    {
        PrimaryCaption.FontSize = SecondaryCaption.FontSize = _captionScale * Math.Clamp(ActualHeight / 27, 14, 54);
        Captions.MaxWidth = Math.Max(0, ActualWidth - 24);
    }

    private void ApplyPrimaryStyle()
    {
        // The separate video renderer accepts installed family names rather than WinUI resource URIs.
        var family = PrimaryCaption.FontFamily.Source;
        _controls?.SetSubtitleStyle(family.Contains('#') ? "Segoe UI" : family, 48 * _captionScale);
    }
}

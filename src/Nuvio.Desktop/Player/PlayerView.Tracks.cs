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
using Nuvio.Application.Streams;
using global::Windows.UI;
using Nuvio.Application.Localization;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    internal PlaybackSubtitles? AddonSubtitles { get; set; }
    private SubtitleMenu? _subtitleMenu;
    private PlaybackMenu<PlaybackTrack> _tracks = new();
    private StackPanel? _trackRows;
    private double _captionScale = 1;
    private bool _topCaptions;
    private bool _shade = true;

    private void ShowSubtitles(object sender, RoutedEventArgs args)
    {
        if (_controls == null) return;
        var menu = new SubtitleMenu(_controls, AddonSubtitles, CloseMenu,
            _window == null ? null : secondary => PickTrack(false, secondary), EditAppearance, EditTiming);
        OpenMenu(UiStrings.Current[LabelKey.ComposePlayerSubtitles], sender, menu);
    }

    private void ArrangeSubtitleMenu()
    {
        if (_subtitleMenu == null) return;
        SubtitleCard.Width = Math.Clamp(PlayerStage.ActualWidth - 24, 0, 436);
        SubtitleCard.Margin = new(12, Math.Max(12, (PlayerStage.ActualHeight - SubtitleCard.MaxHeight) / 2), 12, 12);
        _subtitleMenu.Adapt(SubtitleCard.Width, Math.Min(PlayerStage.ActualHeight - 26, SubtitleCard.MaxHeight - 2));
    }

    private AlignmentPanel EditTiming(bool secondary)
    {
        var panel = new AlignmentPanel(_player, _controls!, _alignment, secondary, _speechMonitor != null);
        panel.MonitoringChanged += MonitorSpeech;
        panel.CloseRequested += CloseMenu;
        return panel;
    }

    private SubtitleAppearance EditAppearance(bool secondary) =>
        new(secondary ? SecondaryCaption : PrimaryCaption, _captionScale, _shade, _topCaptions,
            (scale, shade, top) => ApplyCaptions(scale, shade, top, !secondary || scale != _captionScale));

    private void ApplyCaptions(double scale, bool shade, bool top, bool updateRenderer)
    {
        _captionScale = scale;
        _shade = shade;
        _topCaptions = top;
        SecondaryLine.Background = PrimaryLine.Background =
            new SolidColorBrush(shade ? ColorHelper.FromArgb(173, 0, 0, 0) : Colors.Transparent);
        Captions.VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        PositionCaptions();
        if (updateRenderer) ApplyPrimaryStyle();
    }

    private void ShowAudio(object sender, RoutedEventArgs args)
    {
        if (_controls == null) return;
        OpenMenu(UiStrings.Current[LabelKey.ComposePlayerAudio], sender);
        AddCompactVolume();
        _tracks = new();
        if (_window != null)
            Row(UiStrings.Current[LabelKey.WindowsAddAudioFile], () => PickTrack(true, false));
        AddDelay(_controls.AudioDelay, _controls.SetAudioDelay);
        Label(UiStrings.Current[LabelKey.ComposePlayerAudioTracks], true);
        _trackRows = new StackPanel { Spacing = 4 };
        PanelRows.Children.Add(_trackRows);
        RefreshAudioTracks();
    }

    private void RefreshAudioTracks()
    {
        if (_trackRows == null || _controls == null) return;
        var items = _controls.AudioTracks;
        var selection = _controls.AudioId;
        var change = _tracks.Update(items, selection);
        if (change == MenuChange.None && _trackRows.Children.Count != 0) return;
        if (change != MenuChange.Append) _trackRows.Children.Clear();
        if (items.Count == 0)
            _trackRows.Children.Add(new TextBlock { Text = UiStrings.Current[LabelKey.ComposePlayerNoAudioTracksAvailable], Margin = new Thickness(10) });
        for (int i = _trackRows.Children.Count; i < _tracks.Rows.Count; i++)
        {
            var track = _tracks.Rows[i];
            var detail = track.IsExternal ? UiStrings.Current[LabelKey.WindowsExternalFile] : track.Language;
            var button = Row(track.Label, () => Complete(() => _controls.SelectAudio(track.Id)),
                selection == track.Id, _trackRows, detail);
            AutomationProperties.SetAutomationId(button, $"AudioTrack{track.Id}");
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
            else _subtitleMenu?.LoadFile(selected.Path, secondary);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException)
        {
            if (_detached || request.IsCancellationRequested) return;
            if (audio) Label(UiStrings.Current[LabelKey.WindowsPickerError]);
            else _subtitleMenu?.ReportPickerError();
        }
        finally
        {
            if (_operation == request) _operation = null;
        }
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

    private void ResizeCaptions()
    {
        PrimaryCaption.FontSize = SecondaryCaption.FontSize = _captionScale * Math.Clamp(PlayerStage.ActualHeight / 27, 14, 54);
        Captions.MaxWidth = Math.Max(0, PlayerStage.ActualWidth - 24);
    }

    private void ApplyPrimaryStyle()
    {
        // The separate video renderer accepts installed family names rather than WinUI resource URIs.
        var family = PrimaryCaption.FontFamily.Source;
        _controls?.SetSubtitleStyle(family.Contains('#') ? "Segoe UI" : family, 48 * _captionScale);
    }
}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Nuvio.Application.Player;
using Nuvio.Application.Player.Controls;
using Nuvio.Domain.Streams;
using Nuvio.Application.Localization;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    private bool _canPlayNext;
    private Action? _changeSource;
    private Action? _external;
    private PlayerStreamLoader? _loadStreams;
    private Action<bool, StreamPlan>? _playStream;
    private CancellationTokenSource? _operation;
    private Control? _returnTo;
    private Storyboard? _panelAnimation, _sourceAnimation;
    private const string ResolutionName = "RTX Super Resolution";
    private ToggleSwitch? _resolution;
    private TextBlock? _resolutionStatus;
    private TextBlock? _videoInfo;
    private TextBlock? _waitInfo;
    private Slider? _compactVolume;

    private bool MenuOpen => Modal.Visibility == Visibility.Visible;

    internal void EnableChangeSource(Action change) => _changeSource = change;

    internal void EnableExternal(string player, Action open)
    {
        _external = open;
        var label = PlayerLayout.ExternalLabel(true, player, UiStrings.Current)!;
        AutomationProperties.SetName(External, label);
        ToolTipService.SetToolTip(External, label);
    }

    internal void EnableStreams(PlayerStreamLoader loadStreams,
        Action<bool, StreamPlan> playStream, bool canPlayNext)
    {
        _canPlayNext = canPlayNext;
        _loadStreams = loadStreams;
        _playStream = playStream;
    }

    private void OpenExternal(object sender, RoutedEventArgs args) => _external?.Invoke();

    private void ClearMenu()
    {
        StopPanelMotion();
        _operation?.Cancel();
        _operation = null;
        _resolution = null;
        _resolutionStatus = null;
        _videoInfo = _waitInfo = null;
        _compactVolume = null;
        PanelRows.Children.Clear();
        _trackRows = null;
        if (_subtitleMenu != null)
        {
            _subtitleMenu.CancelRequest();
            _subtitleMenu = null;
            SubtitleCard.Child = null;
            SubtitleCard.Visibility = Visibility.Collapsed;
            Chrome.Visibility = Visibility.Visible;
            PositionCaptions();
        }
    }

    private void OpenMenu(string title, object? from = null, SubtitleMenu? subtitles = null)
    {
        CancelHold();
        ClearPreview();
        bool opening = !MenuOpen;
        if (opening) _returnTo = from is Control { FocusState: FocusState.Keyboard } focused && focused != this
            ? focused : null;
        Reveal();
        ClearMenu();
        PanelCard.Visibility = VisibleWhen(subtitles == null);
        Modal.Visibility = Visibility.Visible;
        var focus = _returnTo != null ? FocusState.Keyboard : FocusState.Programmatic;
        if (subtitles == null)
        {
            PanelTitle.Text = title;
            PanelScroll.ChangeView(null, 0, null, true);
            ClosePanel.Focus(focus);
        }
        else
        {
            SubtitleCard.Child = _subtitleMenu = subtitles;
            Chrome.Visibility = Visibility.Collapsed;
            ArrangeSubtitleMenu();
            PositionCaptions();
            SubtitleCard.Visibility = Visibility.Visible;
            subtitles.FocusClose(focus);
        }
        if (opening || subtitles != null) EnterPanel(opening);
        else RevealPanelPage(PanelRows, forward: true);
    }

    private void CloseMenu(object sender, RoutedEventArgs args) => CloseMenu();
    private void DismissModal(object sender, TappedRoutedEventArgs args) => CloseMenu();

    private void CloseMenu()
    {
        if (Modal.Visibility != Visibility.Visible) return;
        ClearMenu();
        Modal.Visibility = Visibility.Collapsed;
        if (_detached) return;
        Reveal();
        if (Recovery.Visibility == Visibility.Visible) FocusRecovery();
        else if (_returnTo is not { IsLoaded: true, IsEnabled: true, Visibility: Visibility.Visible } control ||
                 !control.Focus(FocusState.Keyboard)) Focus(FocusState.Programmatic);
        _returnTo = null;
    }

    private void Complete(Action? action)
    {
        CloseMenu();
        action?.Invoke();
    }

    private TextBlock Label(string text, bool section = false)
    {
        var label = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = (FontFamily)Microsoft.UI.Xaml.Application.Current.Resources[section ? "StrongFace" : "BodyFace"],
            FontSize = section ? 16 : 14,
            Opacity = section ? 1 : .78,
            Margin = new Thickness(10, section ? 12 : 6, 10, 6)
        };
        PanelRows.Children.Add(label);
        return label;
    }

    private Button Row(string label, Action click, bool? selected = null, StackPanel? container = null, string? detail = null)
    {
        var content = new StackPanel { Spacing = 3 };
        content.Children.Add(new TextBlock
        {
            FontFamily = (FontFamily)Microsoft.UI.Xaml.Application.Current.Resources["StrongFace"],
            FontSize = 16, Text = (selected == true ? "✓  " : "") + label, TextWrapping = TextWrapping.Wrap
        });
        if (!string.IsNullOrWhiteSpace(detail)) content.Children.Add(new TextBlock
        {
            FontFamily = (FontFamily)Microsoft.UI.Xaml.Application.Current.Resources["BodyFace"],
            FontSize = 13, Text = detail, Opacity = .72, TextWrapping = TextWrapping.Wrap, MaxLines = 4,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        var button = new Button
        {
            Style = DesignMetrics.Style("CinematicButton"),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            Content = content, CornerRadius = new(14), Padding = new(14, 10, 14, 10), MinHeight = 44,
            BorderThickness = new(0),
            Background = (Brush)Microsoft.UI.Xaml.Application.Current.Resources[selected == true ? "PlayerSelection" : "FieldSurface"],
            Foreground = (Brush)Microsoft.UI.Xaml.Application.Current.Resources[selected == true ? "PlayerSelectionInk" : "PrimaryText"]
        };
        AutomationProperties.SetName(button, selected == true ? UiStrings.Current.Format(LabelKey.WindowsSelected, label) : label);
        if (!string.IsNullOrWhiteSpace(detail)) AutomationProperties.SetHelpText(button, detail);
        button.Click += (_, _) => click();
        (container ?? PanelRows).Children.Add(button);
        return button;
    }

    private ToggleSwitch Option(string title, bool enabled, Action<bool> apply)
    {
        var toggle = new ToggleSwitch
        {
            Style = DesignMetrics.Style("CinematicSwitch"),
            // Leave OnContent and OffContent to WinUI's localized state labels.
            Header = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap },
            IsOn = enabled, Margin = new Thickness(10, 2, 10, 2)
        };
        AutomationProperties.SetName(toggle, title);
        toggle.Toggled += (_, _) => apply(toggle.IsOn);
        PanelRows.Children.Add(toggle);
        return toggle;
    }

    private void RefreshResolution()
    {
        if (_resolution == null || _resolutionStatus == null ||
            _controls is not Nuvio.Application.Player.IVideoAdjustments video) return;
        // A successful request alone does not mean the renderer is enhancing the current frame.
        var strings = UiStrings.Current;
        var output = strings.Format(LabelKey.WindowsVideoOutput, ResolutionName);
        var text = $"{output} · {strings[video.SuperResolutionActive ? LabelKey.WindowsResolutionActive : LabelKey.ComposeActionOff]}";
        if (_resolutionStatus.Text == text) return;
        _resolutionStatus.Text = text;
        AutomationProperties.SetHelpText(_resolution, text);
    }

    private void ShowVideoOptions(Nuvio.Application.Player.IVideoAdjustments video)
    {
        Label(UiStrings.Current.Format(LabelKey.WindowsVideoOutput, video.HdrActive ? "HDR" : "SDR"));
        if (video.SuperResolutionSupported)
        {
            _resolution = Option(ResolutionName, video.SuperResolutionRequested, video.SetSuperResolution);
            _resolutionStatus = Label("");
            AutomationProperties.SetLiveSetting(_resolutionStatus, AutomationLiveSetting.Polite);
            RefreshResolution();
        }
    }

    private void ShowBrightness(Nuvio.Application.Player.IVideoAdjustments video)
    {
        Label(UiStrings.Current[LabelKey.SettingsProfilePreferences], true);
        var label = Label(UiStrings.Current.Format(LabelKey.ComposePlayerBrightnessLevel, NumericText($"{video.Brightness:P0}")));
        var slider = new Slider
        {
            Minimum = 0, Maximum = 100, StepFrequency = 1, Value = video.Brightness * 100, Margin = new(12, 0, 12, 0)
        };
        AutomationProperties.SetName(slider, UiStrings.Current[LabelKey.ComposePlayerBrightness]);
        slider.ValueChanged += (_, args) =>
        {
            label.Text = UiStrings.Current.Format(LabelKey.ComposePlayerBrightnessLevel, NumericText($"{args.NewValue:0}%"));
            video.SetBrightness((float)args.NewValue / 100);
        };
        PanelRows.Children.Add(slider);
    }

    private void AddCompactVolume()
    {
        if (VolumeTrack.Visibility == Visibility.Visible) return;
        var strings = UiStrings.Current;
        var volume = new Slider
        {
            Minimum = 0, Maximum = 150, StepFrequency = 1, Value = _player.Snapshot.Volume,
            Margin = new(12, 2, 12, 4)
        };
        _compactVolume = volume;
        AutomationProperties.SetName(volume, strings[LabelKey.ComposePlayerVolume]);
        AutomationProperties.SetAutomationId(volume, "CompactVolume");
        void Describe() => volume.Header = strings.Format(LabelKey.ComposePlayerVolumeLevel, NumericText($"{volume.Value:0}%"));
        Describe();
        volume.ValueChanged += (_, args) =>
        {
            Describe();
            if (!_updating && volume == _compactVolume) SetVolume(args.NewValue);
        };
        PanelRows.Children.Add(volume);
    }

    private void ShowPlaybackInfo(object sender)
    {
        OpenMenu(UiStrings.Current[LabelKey.WindowsPlaybackInfo], sender);
        _videoInfo = Label("", true);
        _waitInfo = Label("");
        RefreshPlaybackInfo(Environment.TickCount64);
    }

    private void RefreshPlaybackInfo(long now)
    {
        if (_waitInfo == null || _videoInfo == null) return;
        var labels = UiStrings.Current;
        var state = _player.Snapshot;
        string info = PositionText(state.Position, state.Duration);
        if (_player is IVideoDetails { Details: { Width: > 0, Height: > 0 } data })
        {
            var active = labels[data.Hardware ? LabelKey.WindowsResolutionActive : LabelKey.ComposeActionOff];
            var output = labels.Format(LabelKey.WindowsVideoOutput, data.HdrOutput ? "HDR" : "SDR");
            var fps = double.IsFinite(data.FramesPerSecond) && data.FramesPerSecond > 0
                ? $"  ·  {data.FramesPerSecond:0.##} fps" : "";
            info = $"{data.Width} × {data.Height}{fps}\n{output}\n" +
                $"{labels[LabelKey.WindowsHardwareDecoding]}  ·  {active}";
        }
        var waits = $"{labels[LabelKey.PartyBuffering]}  × {_wait.Interruptions}  ·  " +
            FormatTime(_wait.BufferingMs(now) / 1000);
        if (_videoInfo.Text != info) _videoInfo.Text = info;
        if (_waitInfo.Text != waits) _waitInfo.Text = waits;
    }

    private void ShowSettings(object sender, RoutedEventArgs args)
    {
        OpenMenu(UiStrings.Current[LabelKey.PlayerActionVideoSettings], sender);
        AddCompactVolume();
        if (_controls is Nuvio.Application.Player.IVideoAdjustments profileVideo) ShowBrightness(profileVideo);
        Label(UiStrings.Current[LabelKey.WindowsCurrentVideoOnly], true);
        Row(UiStrings.Current[_crop ? LabelKey.WindowsFitVideo : LabelKey.WindowsFillScreen],
            () => Complete(() => ToggleFit(this, args)));
        if (Fullscreen.Visibility == Visibility.Collapsed)
            Row(AutomationProperties.GetName(Fullscreen), () => Complete(ToggleFullscreen));
        if (_controls != null)
        {
            if (_controls.HardwareAvailable)
                Option(UiStrings.Current[LabelKey.WindowsHardwareDecoding], _controls.HardwareEnabled, _controls.SetHardware);
            else Label(UiStrings.Current[LabelKey.WindowsHardwareUnavailable]);
            if (_controls is Nuvio.Application.Player.IVideoAdjustments video) ShowVideoOptions(video);
            if (party?.Snapshot == null && PendingPartyPreview == null)
                Option(UiStrings.Current[LabelKey.WindowsHoldDoubleSpeed], _allowBoost, value => _allowBoost = value);
            Row(UiStrings.Current[LabelKey.ComposePlayerSpeed], () => ShowSpeed(sender, args));
        }
        Option(UiStrings.Current[LabelKey.SettingsAppearanceReduceMotion], _overlay.ReduceMotion, value =>
        {
            _overlay.ReduceMotion = value;
            UpdateMotion();
        });
        Option(UiStrings.Current[LabelKey.WindowsShowTitlePaused], _showPause, value => _showPause = value);
        if (_controls != null)
        {
            Label(UiStrings.Current[LabelKey.ComposeSettingsPagePlayback], true);
            Row(UiStrings.Current[LabelKey.ComposePlayerSubtitles], () => ShowSubtitles(sender, args));
            Row(UiStrings.Current[LabelKey.ComposePlayerAudio], () => ShowAudio(sender, args));
        }
        if (_chapters.Count > 0 && _player.Snapshot.CanSeek && TransportAllowed)
            Row(UiStrings.Current[LabelKey.ComposePlayerChapters], () => ShowChapters(sender, args));
        if (_changeSource != null) Row(UiStrings.Current[LabelKey.ComposePlayerSources], () => ShowSources(sender, args));
        if (CanPlayNext) Row(UiStrings.Current[LabelKey.PlayerNextEpisode], () => PlayNext(sender, args));
        if (_external != null) Row(AutomationProperties.GetName(External), () => Complete(_external));
        if (party != null && PendingPartyPreview == null)
            Row(UiStrings.Current[LabelKey.PartyTitle], () => Complete(() => ShowParty(sender, args)));
        var info = Row(UiStrings.Current[LabelKey.WindowsPlaybackInfo], () => ShowPlaybackInfo(sender));
        AutomationProperties.SetAcceleratorKey(info, "I");
    }

    private void ShowSpeed(object sender, RoutedEventArgs args)
    {
        if (_controls == null) return;
        OpenMenu(UiStrings.Current[LabelKey.ComposePlayerSpeed], sender);
        if (party?.Snapshot != null || PendingPartyPreview != null)
        {
            Label(UiStrings.Current[LabelKey.WindowsPartySpeed]);
            return;
        }
        foreach (var speed in new[] { .25, .5, .75, 1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4 })
            Row($"{speed:0.##}×", () => Complete(() => _controls.SetRate(speed)), _controls.Rate == speed);
    }

    private void ShowChapters(object sender, RoutedEventArgs args)
    {
        if (!TransportAllowed || !_player.Snapshot.CanSeek) return;
        OpenMenu(UiStrings.Current.Format(LabelKey.ComposePlayerPanelChapters, _chapters.Count), sender);
        foreach (var chapter in _chapters)
            Row(chapter.Title, () => Complete(() => SeekTo(chapter.Start.TotalSeconds)),
                detail: FormatTime((long)chapter.Start.TotalSeconds));
    }

    private void ShowSources(object sender, RoutedEventArgs args) => OpenStreams(sender, false);
    private void PlayNext(object sender, RoutedEventArgs args) => OpenStreams(sender, true);

    private void OpenStreams(object sender, bool next)
    {
        if (next && !CanPlayNext) return;
        if (_loadStreams == null || _playStream == null)
        {
            if (!next) Complete(_changeSource);
            return;
        }
        OpenMenu(next ? UiStrings.Current[LabelKey.PlayerNextEpisode] : UiStrings.Current[LabelKey.ComposePlayerSources], sender);
        var results = new PlaybackMenu<StreamOption>();
        var action = next ? Row(UiStrings.Current[LabelKey.WindowsPlayNextEpisode], () =>
        {
            if (results.Rows.Count > 0) Complete(() => _playStream(true, StreamPlan.Automatic(results.Rows)));
        }) : Row(UiStrings.Current[LabelKey.WindowsAnotherProvider], () => Complete(_changeSource));
        var list = new StackPanel { Spacing = 4 };
        var status = Label("");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        Row(UiStrings.Current[LabelKey.ComposePlayerReload], () => LoadStreams(next, status, list, results, action, refresh: true));
        PanelRows.Children.Add(list);
        LoadStreams(next, status, list, results, action, refresh: false);
    }

    private async void LoadStreams(bool next, TextBlock status, StackPanel list, PlaybackMenu<StreamOption> results,
        Button action, bool refresh)
    {
        _operation?.Cancel();
        using var request = _operation = new CancellationTokenSource();
        if (next) action.IsEnabled = false;
        status.Text = UiStrings.Current[LabelKey.StreamsFindingStreams];
        Show(status, true);
        try
        {
            var pending = _loadStreams!(next, request.Token, refresh);
            bool immediate = pending.IsCompleted;
            var items = await pending;
            if (request.IsCancellationRequested || _detached) return;
            if (next) action.IsEnabled = items.Count != 0;
            Show(status, items.Count == 0);
            status.Text = items.Count == 0 ? UiStrings.Current[LabelKey.ComposePlayerNoStreamsFound] : "";
            if (items.Count == 0) FormFeedback.Announce(status);
            else if (refresh)
                FrameworkElementAutomationPeer.CreatePeerForElement(PanelTitle)?.RaiseNotificationEvent(
                    AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.MostRecent,
                    $"{UiStrings.Current[LabelKey.ComposePlayerSources]} · {items.Count}", "Nuvio.Streams");
            var change = results.Update(items);
            if (change == MenuChange.None) return;
            if (change == MenuChange.Replace) list.Children.Clear();
            for (int i = list.Children.Count; i < results.Rows.Count; i++)
            {
                var item = results.Rows[i];
                Row(item.Name, () => Complete(() => _playStream?.Invoke(next, StreamPlan.Manual(item))),
                    container: list, detail: item.Description);
            }
            if (change == MenuChange.Replace)
            {
                _sourceAnimation?.Stop();
                // The panel already reveals cached results and fast provider responses.
                _sourceAnimation = !immediate && AnimatePanels && list.Children.Count > 0 &&
                    _panelAnimation?.GetCurrentState() != ClockState.Active ? FadeIn(list) : null;
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            // The provider error can include credentials or a private URL.
            if (!request.IsCancellationRequested && !_detached)
            {
                status.Text = UiStrings.Current[LabelKey.WindowsStreamLoadFailed];
                FormFeedback.Announce(status);
            }
        }
        finally
        {
            if (ReferenceEquals(_operation, request)) _operation = null;
        }
    }
}

using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Alignment;
using Nuvio.Application.Player;
using Nuvio.Domain.Alignment;
using Nuvio.Application.Localization;

namespace Nuvio.Desktop.Alignment;

public sealed partial class AlignmentPanel : UserControl
{
    private readonly IVideoPlayer player;
    private readonly IPlaybackControls controls;
    private readonly SubtitleAlignment? alignment;
    private readonly bool secondary;
    private CancellationTokenSource? pending;
    private AlignmentProposal? proposed;
    private bool installed;
    private bool following;
    private bool compact;
    private long delay;
    private static UiStrings Labels => UiStrings.Current;

    public event Action? CloseRequested;
    internal event Action<bool>? MonitoringChanged;

    public AlignmentPanel(IVideoPlayer player, IPlaybackControls controls, SubtitleAlignment? alignment,
        bool secondary, bool monitoring)
    {
        this.player = player;
        this.controls = controls;
        this.secondary = secondary;
        this.alignment = secondary ? null : alignment;
        following = this.alignment != null && monitoring;
        InitializeComponent();
        FlowDirection = Labels.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        foreach (var button in Adjustments.Children.OfType<Button>())
        {
            var step = int.Parse((string)button.Tag, CultureInfo.InvariantCulture);
            var label = step == 0 ? $"{Labels[LabelKey.ComposePlayerReset]} · {Labels[LabelKey.ComposePlayerSubtitleDelay]}"
                : Milliseconds(step);
            AutomationProperties.SetAutomationId(button, $"SubtitleDelay{button.Tag}");
            AutomationProperties.SetName(button, label);
            ToolTipService.SetToolTip(button, label);
        }
        delay = (long)(secondary ? controls.SecondarySubtitleDelay : controls.SubtitleDelay).TotalMilliseconds;
        Delay.Text = Milliseconds(delay);
        if (this.alignment == null) return;
        AutoSync.Visibility = Visibility.Visible;
        AddReference(Labels[LabelKey.WindowsAutoReference]);
        AddReference(Labels[LabelKey.WindowsSpeechReference]);
        foreach (var track in controls.SubtitleTracks.Where(t => !t.IsExternal && t.Id != controls.SubtitleId))
            AddReference(track.Label, track.Id);
        Reference.SelectedIndex = 0;
    }

    private void AdaptLayout(object sender, SizeChangedEventArgs e)
    {
        // Keep opposite steps either side of reset when the four values need two rows.
        bool narrow = e.NewSize.Width < 76 + 196 * DesktopMotion.SystemSettings.TextScaleFactor;
        if (narrow == compact) return;
        compact = narrow;
        Adjustments.RowSpacing = compact ? 6 : 0;
        Grid.SetRowSpan(ResetDelay, compact ? 2 : 1);
        foreach (var step in new[] { EarlierLarge, EarlierSmall, LaterSmall, LaterLarge })
            Grid.SetColumnSpan(step, compact ? 2 : 1);
        Grid.SetColumn(EarlierSmall, compact ? 0 : 1);
        Grid.SetColumn(LaterLarge, compact ? 3 : 4);
        Grid.SetRow(EarlierSmall, compact ? 1 : 0);
        Grid.SetRow(LaterSmall, compact ? 1 : 0);
        Grid.SetRow(ModelAction, compact ? 1 : 0);
        Grid.SetColumn(ModelAction, compact ? 0 : 1);
        ModelAction.MaxWidth = compact ? double.PositiveInfinity : 150;
        ModelAction.Margin = new Thickness(0, compact ? 8 : 0, 0, 0);
    }

    private void AddReference(string label, int? id = null)
    {
        var item = new ComboBoxItem { Content = label, Tag = id };
        ToolTipService.SetToolTip(item, label);
        Reference.Items.Add(item);
    }

    private static string Milliseconds(long value)
    {
        var signed = value.ToString("+0;-0;0", CultureInfo.InvariantCulture);
        return Labels.Format(LabelKey.WindowsDelay, Labels.IsRightToLeft ? $"\u200e{signed}\u200e" : signed);
    }

    private async void Opened(object sender, RoutedEventArgs e)
    {
        if (alignment != null) await RunAsync(null, CheckModelAsync);
    }

    private void Stop(object sender, RoutedEventArgs e) => pending?.Cancel();
    private void Closed(object sender, RoutedEventArgs e) => pending?.Cancel();

    private void Status(string? text)
    {
        Message.Text = text ?? "";
        Message.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ResetSuggestion()
    {
        if (proposed != null)
        {
            proposed = null;
            Analyze.Style = DesignMetrics.Style("WrappedDialogPrimaryAction");
            Apply.Visibility = Visibility.Collapsed;
        }
        Status(null);
    }

    private void MethodChanged(object sender, SelectionChangedEventArgs e)
    {
        ResetSuggestion();
        if (Reference.SelectedItem is ComboBoxItem choice) ToolTipService.SetToolTip(Reference, choice.Content);
    }

    private void Adjust(object sender, RoutedEventArgs e)
    {
        StopFollowing();
        ResetSuggestion();
        int step = int.Parse((string)((Button)sender).Tag, CultureInfo.InvariantCulture);
        delay = SubtitleTimeline.Adjust(delay, step);
        controls.SetSubtitleDelay(TimeSpan.FromMilliseconds(delay), secondary);
        Delay.Text = Milliseconds(delay);
    }

    private async Task CheckModelAsync(CancellationToken ct)
    {
        if (alignment == null) return;
        installed = await alignment.Model.InstalledAsync(ct);
        ct.ThrowIfCancellationRequested();
        ModelState.Text = installed ? "Silero V5  ✓" : "Silero V5 · 476 KB";
        ModelAction.Content = installed ? UiStrings.Current[LabelKey.ActionRemove] : UiStrings.Current[LabelKey.ActionInstall];
        AutomationProperties.SetName(ModelAction, $"{ModelAction.Content} · {Labels[LabelKey.WindowsSpeechModel]}");
        Monitoring.Visibility = (installed || following) && MonitoringChanged != null ? Visibility.Visible : Visibility.Collapsed;
        Follow.Content = Labels[following ? LabelKey.WindowsStopMonitoring : LabelKey.WindowsStartMonitoring];
    }

    private void ToggleMonitoring(object sender, RoutedEventArgs e)
    {
        if (alignment == null) return;
        ResetSuggestion();
        if (following)
        {
            StopFollowing();
            Status($"{Labels[LabelKey.AudioSyncSettingTitle]} · {Labels[LabelKey.ComposeActionOff]}\n{Milliseconds(delay)}");
            return;
        }
        if (controls.AudioId == null || controls.SubtitleId == null && controls.ExternalSubtitlePath == null)
        {
            Status(Labels[LabelKey.WindowsTracksRequired]);
            return;
        }
        MonitoringChanged?.Invoke(true);
        CloseRequested?.Invoke();
    }

    private void StopFollowing()
    {
        if (!following) return;
        following = false;
        Follow.Content = Labels[LabelKey.WindowsStartMonitoring];
        MonitoringChanged?.Invoke(false);
    }

    private async void ToggleModel(object sender, RoutedEventArgs e)
    {
        if (alignment == null) return;
        StopFollowing();
        ResetSuggestion();
        await RunAsync($"{ModelAction.Content} · {Labels[LabelKey.WindowsSpeechModel]}…", async ct =>
        {
            if (installed) await alignment.Model.RemoveAsync(ct);
            else
            {
                Progress.IsIndeterminate = false;
                Progress.Value = 0;
                await alignment.Model.InstallAsync(new Progress<int>(percent =>
                {
                    if (pending?.Token == ct && !ct.IsCancellationRequested) Progress.Value = percent;
                }), ct);
            }
            await CheckModelAsync(ct);
            Status(null);
        });
    }

    private AlignmentSelection Current() => new(controls.Source, controls.AudioId, controls.SubtitleId,
        controls.ExternalSubtitlePath, (Reference.SelectedItem as ComboBoxItem)?.Tag as int?,
        (long)player.Snapshot.Position.TotalMilliseconds, (long)controls.AudioDelay.TotalMilliseconds);

    private bool StillSelected(AlignmentSelection selection) =>
        Current() with { PositionMs = selection.PositionMs } == selection;

    private async void FindTiming(object sender, RoutedEventArgs e)
    {
        if (alignment == null) return;
        StopFollowing();
        ResetSuggestion();
        await RunAsync($"{Analyze.Content}…", async ct =>
        {
            var selection = Current();
            var result = await alignment.AnalyzeAsync(selection, Reference.SelectedIndex == 1, ct);
            ct.ThrowIfCancellationRequested();
            if (!StillSelected(selection)) { Status(Labels[LabelKey.WindowsTrackChanged]); return; }
            if (result == null) { Status(Labels[LabelKey.WindowsNoMatch]); return; }
            var match = result.Match;
            var source = Labels[result.Source == MatchSource.Speech ? LabelKey.WindowsSpeechReference : LabelKey.WindowsSubtitleTracks];
            var evidence = $"{source}\n{Labels[LabelKey.WindowsTimingMatches]} {match.Matches} · " +
                $"{Labels[LabelKey.WindowsTimingConfidence]} {match.Confidence:P0}";
            var timing = match.Timeline;
            if (match.WithinTolerance(100, delay))
            {
                Status($"{evidence}\n{Labels[LabelKey.WindowsWithinTolerance]}");
                return;
            }
            var action = Milliseconds((long)timing.ShiftMs);
            if (timing.Rate != 1)
                action = $"{Labels[LabelKey.WindowsTimingCopy]}\n{timing.Rate:F5}× · {action}";
            Status($"{evidence}\n{action}");
            proposed = result;
        });
    }

    private async void Accept(object sender, RoutedEventArgs e)
    {
        if (alignment == null || proposed is not { } result) return;
        ResetSuggestion();
        await RunAsync($"{Apply.Content}…", async ct =>
        {
            if (!StillSelected(result.Selection)) { Status(Labels[LabelKey.WindowsTrackChanged]); return; }
            if (result.Match.Timeline.Rate == 1)
                controls.SetSubtitleDelay(TimeSpan.FromMilliseconds(result.Match.Timeline.ShiftMs));
            else
            {
                var path = await alignment.RetimeAsync(result, ct);
                ct.ThrowIfCancellationRequested();
                if (!StillSelected(result.Selection)) { Status(Labels[LabelKey.WindowsTrackChanged]); return; }
                if (!await controls.LoadPrimarySubtitleAsync(path, ct))
                {
                    Status(Labels[LabelKey.WindowsSubtitleOpenFailed]);
                    proposed = result;
                    return;
                }
                controls.SetSubtitleDelay(TimeSpan.Zero);
            }
            CloseRequested?.Invoke();
        });
    }

    private async Task RunAsync(string? status, Func<CancellationToken, Task> operation)
    {
        if (pending != null) return;
        using var request = new CancellationTokenSource();
        pending = request;
        foreach (var button in Adjustments.Children.OfType<Button>()) button.IsEnabled = false;
        Reference.IsEnabled = ModelAction.IsEnabled = Follow.IsEnabled = false;
        Apply.Visibility = Analyze.Visibility = Visibility.Collapsed;
        Progress.IsIndeterminate = true;
        Cancel.Visibility = Progress.Visibility = Visibility.Visible;
        Status(status);
        try { await operation(request.Token); }
        catch (OperationCanceledException) { Status(null); }
        catch (AlignmentException error) { Status(error.Message); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            Status(Labels[LabelKey.WindowsFileAccessFailed]);
        }
        finally
        {
            pending = null;
            foreach (var button in Adjustments.Children.OfType<Button>()) button.IsEnabled = true;
            Reference.IsEnabled = ModelAction.IsEnabled = Follow.IsEnabled = true;
            Progress.IsIndeterminate = false;
            Cancel.Visibility = Progress.Visibility = Visibility.Collapsed;
            Analyze.Visibility = Visibility.Visible;
            Analyze.Style = DesignMetrics.Style(proposed == null ? "WrappedDialogPrimaryAction" : "WrappedDialogAction");
            Apply.Visibility = proposed == null ? Visibility.Collapsed : Visibility.Visible;
            if (proposed != null && IsLoaded) Apply.StartBringIntoView();
        }
    }
}

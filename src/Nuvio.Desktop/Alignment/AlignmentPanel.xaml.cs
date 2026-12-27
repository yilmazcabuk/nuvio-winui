using System.Globalization;
using Microsoft.UI.Xaml;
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
    private readonly SubtitleAlignment alignment;
    private CancellationTokenSource? pending;
    private AlignmentProposal? proposed;
    private bool installed;
    private bool following;
    private long delay;

    public event Action? CloseRequested;
    internal event Action<bool>? MonitoringChanged;

    public AlignmentPanel(IVideoPlayer player, IPlaybackControls controls, SubtitleAlignment alignment,
        bool monitoring = false)
    {
        this.player = player;
        this.controls = controls;
        this.alignment = alignment;
        following = monitoring;
        InitializeComponent();
        SelectedTrack.Text = controls.SubtitleTracks.FirstOrDefault(t => t.Id == controls.SubtitleId)?.Label
            ?? (controls.ExternalSubtitlePath == null ? "Select a primary subtitle" : "External subtitle");
        Reference.Items.Add(new ComboBoxItem { Content = "Automatic · embedded, then speech" });
        Reference.Items.Add(new ComboBoxItem { Content = "Speech in the selected audio track" });
        foreach (var track in controls.SubtitleTracks.Where(t => !t.IsExternal && t.Id != controls.SubtitleId))
            Reference.Items.Add(new ComboBoxItem { Content = track.Label, Tag = track.Id });
        Reference.SelectedIndex = 0;
        delay = (long)controls.SubtitleDelay.TotalMilliseconds;
        Delay.Text = Milliseconds(delay);
    }

    private static string Milliseconds(long value) => $"{value:+0;-0;0} ms";
    private async void Opened(object sender, RoutedEventArgs e)
    {
        CloseButton.Focus(FocusState.Programmatic);
        await RunAsync(null, CheckModelAsync);
    }

    private void Stop(object sender, RoutedEventArgs e) => pending?.Cancel();
    private void Closed(object sender, RoutedEventArgs e) => pending?.Cancel();
    private void Dismiss(object sender, RoutedEventArgs e)
    {
        pending?.Cancel();
        CloseRequested?.Invoke();
    }

    private void Status(string? text)
    {
        Message.Text = text ?? "";
        Message.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ResetSuggestion()
    {
        proposed = null;
        Apply.Visibility = Visibility.Collapsed;
        Status(null);
    }

    private void MethodChanged(object sender, SelectionChangedEventArgs e) => ResetSuggestion();

    private void Adjust(object sender, RoutedEventArgs e)
    {
        StopFollowing();
        ResetSuggestion();
        int step = int.Parse((string)((Button)sender).Tag, CultureInfo.InvariantCulture);
        delay = SubtitleTimeline.Adjust(delay, step);
        controls.SetSubtitleDelay(TimeSpan.FromMilliseconds(delay));
        Delay.Text = Milliseconds(delay);
    }

    private async Task CheckModelAsync(CancellationToken ct)
    {
        installed = await alignment.Model.InstalledAsync(ct);
        ct.ThrowIfCancellationRequested();
        ModelState.Text = installed ? "Installed · Silero V5" : "Silero V5 · 476 KB · offline";
        ModelAction.Content = installed ? UiStrings.Current[LabelKey.ActionRemove] : UiStrings.Current[LabelKey.ActionInstall];
        Monitoring.Visibility = (installed || following) && MonitoringChanged != null ? Visibility.Visible : Visibility.Collapsed;
        Follow.Content = following ? "Stop speech sync" : "Start speech sync while playing";
    }

    private void ToggleMonitoring(object sender, RoutedEventArgs e)
    {
        ResetSuggestion();
        if (following)
        {
            StopFollowing();
            Status("Speech sync stopped. Current delay kept.");
            return;
        }
        if (controls.AudioId == null || controls.SubtitleId == null && controls.ExternalSubtitlePath == null)
        {
            Status("Select audio and a primary text subtitle first.");
            return;
        }
        MonitoringChanged?.Invoke(true);
        CloseRequested?.Invoke();
    }

    private void StopFollowing()
    {
        if (!following) return;
        following = false;
        Follow.Content = "Start speech sync while playing";
        MonitoringChanged?.Invoke(false);
    }

    private async void ToggleModel(object sender, RoutedEventArgs e)
    {
        StopFollowing();
        ResetSuggestion();
        await RunAsync(installed ? "Removing speech model…" : "Installing speech model…", async ct =>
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
            Status(installed ? "Speech model ready." : "Speech model removed.");
        });
    }

    private AlignmentSelection Current() => new(controls.Source, controls.AudioId, controls.SubtitleId,
        controls.ExternalSubtitlePath, (Reference.SelectedItem as ComboBoxItem)?.Tag as int?,
        (long)player.Snapshot.Position.TotalMilliseconds, (long)controls.AudioDelay.TotalMilliseconds);

    private bool StillSelected(AlignmentSelection selection) =>
        Current() with { PositionMs = selection.PositionMs } == selection;

    private async void FindTiming(object sender, RoutedEventArgs e)
    {
        StopFollowing();
        ResetSuggestion();
        await RunAsync("Comparing subtitle timing…", async ct =>
        {
            var selection = Current();
            var result = await alignment.AnalyzeAsync(selection, Reference.SelectedIndex == 1, ct);
            ct.ThrowIfCancellationRequested();
            if (!StillSelected(selection)) { Status("The track changed. Try again."); return; }
            if (result == null) { Status("No reliable match. Try another reference or adjust the delay."); return; }
            var match = result.Match;
            var source = result.Source == MatchSource.Speech ? "Speech" : "Embedded subtitles";
            var evidence = $"{source} · {match.Matches} matches · {match.Confidence:P0} confidence";
            var timing = match.Timeline;
            if (match.WithinTolerance(100, delay))
            {
                Status($"{evidence}\nAlready within 100 ms. Timing unchanged.");
                return;
            }
            var action = timing.Rate == 1
                ? $"Set the delay to {Milliseconds((long)timing.ShiftMs)}?"
                : $"Apply {timing.Rate:F5}× timing with a {Milliseconds((long)timing.ShiftMs)} offset to a temporary plain-text copy?";
            Status($"{evidence}\n{action}");
            proposed = result;
        });
    }

    private async void Accept(object sender, RoutedEventArgs e)
    {
        if (proposed is not { } result) return;
        ResetSuggestion();
        await RunAsync("Applying timing…", async ct =>
        {
            if (!StillSelected(result.Selection)) { Status("The track changed. Try again."); return; }
            if (result.Match.Timeline.Rate == 1)
                controls.SetSubtitleDelay(TimeSpan.FromMilliseconds(result.Match.Timeline.ShiftMs));
            else
            {
                var path = await alignment.RetimeAsync(result, ct);
                ct.ThrowIfCancellationRequested();
                if (!StillSelected(result.Selection)) { Status("The track changed. Try again."); return; }
                controls.LoadSubtitle(path);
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
        catch (OperationCanceledException) { Status("Cancelled."); }
        catch (AlignmentException error) { Status(error.Message); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            Status("Could not access local media or model files. Check file permissions and try again.");
        }
        finally
        {
            pending = null;
            foreach (var button in Adjustments.Children.OfType<Button>()) button.IsEnabled = true;
            Reference.IsEnabled = ModelAction.IsEnabled = Follow.IsEnabled = true;
            Progress.IsIndeterminate = false;
            Cancel.Visibility = Progress.Visibility = Visibility.Collapsed;
            Analyze.Visibility = Visibility.Visible;
            Analyze.Style = (Style)App.Current.Resources[proposed == null ? "PrimaryButton" : "DialogAction"];
            Apply.Visibility = proposed == null ? Visibility.Collapsed : Visibility.Visible;
            if (proposed != null)
            {
                Body.UpdateLayout();
                Body.ChangeView(null, Body.ScrollableHeight, null, true);
            }
        }
    }
}

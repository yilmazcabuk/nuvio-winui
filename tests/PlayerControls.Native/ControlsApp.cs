using System.Globalization;
using Microsoft.UI.Xaml;
using Nuvio.Application.Player;
using Nuvio.Application.Player.Controls;
using Nuvio.Desktop.Player;
using Nuvio.Domain.Localization;

namespace Nuvio.Desktop;

/// <summary>Test-only application entry. The production shell, profiles and services never start.</summary>
public partial class App : Microsoft.UI.Xaml.Application
{
    private readonly List<string> results = [];

    public App() => InitializeComponent();

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        Environment.ExitCode = 1;
        var command = Environment.GetCommandLineArgs();
        var layout = command is [_, "--check-dialog-layout", var tag] && UiLocale.Supported.Contains(tag);
        if (!layout && command is not [_, "--check-player-controls" or "--check-player-controls-rtl"
            or "--check-routes" or "--check-windows-shell" or "--check-profile-restore"
            or "--check-navigation" or "--check-navigation-rtl" or "--check-settings" or "--check-motion"
            or "--check-updates" or "--check-updates-rtl" or "--check-design-system" or "--design-system"
            or "--capture-design-screens"])
        {
            Exit();
            return;
        }
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(layout ? command[2] :
            command[1].EndsWith("-rtl", StringComparison.Ordinal) ? "ar-EG" : "en-US");
        if (layout) CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture;
        var window = new Window { Title = "Nuvio controls test" };
        var report = Path.Combine(layout
            ? Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "dialogs", command[2])).FullName
            : AppContext.BaseDirectory, "player-checks.txt");
        UnhandledException += (_, failure) =>
            File.WriteAllText(report, failure.Exception.ToString());
        if (command[1] == "--design-system")
        {
            DesignGallery.Show(window);
            Environment.ExitCode = 0;
            return;
        }
        using var fixture = new MediaFixture();
        PlayerView? view = null;
        try
        {
            if (command[1] == "--capture-design-screens")
            {
                await DesignScreens.CaptureAsync(window, results);
                Environment.ExitCode = 0;
                return;
            }
            if (command[1] == "--check-design-system")
            {
                await DesignGallery.CheckAsync(window, results);
                Environment.ExitCode = 0;
                return;
            }
            if (layout)
            {
                await Integration.UpdatesDialog.CheckLayoutAsync(window, results);
                Environment.ExitCode = 0;
                return;
            }
            if (command[1] == "--check-routes")
            {
                await Home.ProfileBrowser.CheckRoutesAsync(window, results);
                Environment.ExitCode = 0;
                return;
            }
            if (command[1] == "--check-motion")
            {
                await Home.HomeView.CheckMotionAsync(window, results);
                await Details.DetailsView.CheckMotionAsync(window, results);
                Environment.ExitCode = 0;
                return;
            }
            if (command[1] is "--check-navigation" or "--check-navigation-rtl" or "--check-settings")
            {
                if (command[1] != "--check-settings") await Home.HomeView.CheckNavigationAsync(window, results);
                await Settings.SettingsDialog.CheckPreferencesAsync(window, results);
                Environment.ExitCode = 0;
                return;
            }
            if (command[1] is "--check-updates" or "--check-updates-rtl")
            {
                await Integration.UpdatesDialog.CheckReleaseUiAsync(window, results);
                Environment.ExitCode = 0;
                return;
            }
            if (command[1] == "--check-profile-restore")
            {
                await Profiles.ProfilePicker.CheckRestoreAsync(window, results);
                Environment.ExitCode = 0;
                return;
            }
            if (command[1] == "--check-windows-shell")
            {
                WindowsShellChecks.Run(window, results);
                Environment.ExitCode = 0;
                return;
            }
            var session = new Domain.Playback.PlaybackSession(1, "series", "series:1:3", "Afterlight · S01E03", 1, 3) { IsCatalog = true };
            view = new(fixture, session.Title, window.AppWindow, Media.Alignment.AlignmentServices.Create(AppContext.BaseDirectory))
            {
                ShellSession = session
            };
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            view.Loaded += (_, _) => loaded.TrySetResult();
            window.Content = view;
            window.Activate();
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await view.CheckInteractionsAsync(fixture, results);
            view.Detach();
            await PlayerView.CheckCustomizationsAsync(window, results);
            Environment.ExitCode = 0;
        }
        catch (Exception error)
        {
            results.Add($"Failed after {results.Count} checks. {error}");
        }
        finally
        {
            view?.Detach();
            File.WriteAllLines(report, results);
            window.Close();
            Exit();
        }
    }
}

internal sealed class MediaFixture : IVideoPlayer, IPlaybackControls, IVideoSurface, IVideoAdjustments, ILocalSeekPreview, IVideoDetails
{
    public string? LocalVideoPath { get; set; }
    public VideoDetails? Details { get; set; } = new VideoDetails(1920, 1080, 23.976, true, false);
    public PlaybackSnapshot Snapshot { get; set; } =
        new(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(100), true, false, false, 50, null);
    public int PauseChanges { get; private set; }
    public int Seeks { get; private set; }
    public int Width => 640;
    public int Height => 360;
    public bool TryCopyFrame(Span<byte> destination) => false;
    public void SetPaused(bool paused) { Snapshot = Snapshot with { IsPaused = paused }; PauseChanges++; }
    public void Seek(TimeSpan position) { Snapshot = Snapshot with { Position = position }; Seeks++; }
    public void SetVolume(double volume) => Snapshot = Snapshot with { Volume = volume };
    public event Action? OutputChanged { add { } remove { } }
    public void VisitOutput(Action<nint> visitor) { }
    public void Resize(int pixelWidth, int pixelHeight, float scaleX, float scaleY, bool crop) { }
    public string Source => "";
    public IReadOnlyList<PlayerChapter> Chapters => [];
    public IReadOnlyList<PlaybackTrack> AudioTracks { get; set; } = (PlaybackTrack[])[new(2, "Stereo", "en"), new(3, "Surround", "en")];
    public IReadOnlyList<PlaybackTrack> SubtitleTracks { get; set; } = [];
    public bool SecondarySubtitleFailed { get; set; }
    public int? AudioId { get; private set; } = 2;
    public int? SubtitleId { get; private set; }
    public int? SecondarySubtitleId { get; private set; }
    public string? ExternalSubtitlePath => null;
    public string SubtitleText => "";
    public string SecondarySubtitleText => "";
    public TimeSpan AudioDelay { get; private set; }
    public TimeSpan SubtitleDelay { get; private set; }
    public TimeSpan SecondarySubtitleDelay { get; private set; }
    public double Rate { get; private set; } = 1.25;
    public bool HardwareAvailable => true;
    public bool HardwareEnabled { get; private set; }
    public float Brightness { get; private set; } = .5f;
    public void SetBrightness(float level) => Brightness = level;
    public bool HdrActive => false;
    public bool SuperResolutionSupported => true;
    public bool SuperResolutionRequested { get; private set; }
    public bool SuperResolutionActive { get; set; }
    public void SetSuperResolution(bool enabled) => SuperResolutionRequested = enabled;
    public void SetRate(double rate) => Rate = rate;
    public void SetHardware(bool enabled) => HardwareEnabled = enabled;
    public void SetAudioDelay(TimeSpan delay) => AudioDelay = delay;
    public void SetSubtitleDelay(TimeSpan delay, bool secondary = false)
    {
        if (secondary) SecondarySubtitleDelay = delay;
        else SubtitleDelay = delay;
    }
    public void SetSubtitleStyle(string fontFamily, double fontSize) { }
    public void SelectAudio(int id) => AudioId = id;
    public void SelectSubtitle(int? id, bool secondary = false)
    {
        if (secondary) SecondarySubtitleId = id;
        else SubtitleId = id;
    }
    public (string Path, bool Secondary)? LoadedSubtitle { get; private set; }
    public void LoadSubtitle(string path, bool secondary = false) => LoadedSubtitle = (path, secondary);
    public Func<CancellationToken, Task<bool>>? ConfirmPrimary { get; set; }
    public async Task<bool> SelectPrimarySubtitleAsync(int? id, CancellationToken ct)
    {
        if (ConfirmPrimary != null && !await ConfirmPrimary(ct)) return false;
        ct.ThrowIfCancellationRequested();
        SelectSubtitle(id);
        return true;
    }
    public async Task<bool> LoadPrimarySubtitleAsync(string path, CancellationToken ct)
    {
        if (ConfirmPrimary != null && !await ConfirmPrimary(ct)) return false;
        ct.ThrowIfCancellationRequested();
        LoadSubtitle(path);
        return true;
    }
    public void LoadAudio(string path) { }
    public void Dispose() { }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

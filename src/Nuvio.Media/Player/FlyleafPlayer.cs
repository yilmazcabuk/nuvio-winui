using System.Globalization;
using System.Threading.Channels;
using FlyleafLib;
using FlyleafLib.MediaPlayer;
using Nuvio.Application.Player;
using Nuvio.Domain.Playback;
using EnginePlayer = FlyleafLib.MediaPlayer.Player;

namespace Nuvio.Media.Player;

/// <summary>Serializes player mutations outside the UI thread. Flyleaf owns frame timing and presentation.</summary>
public sealed partial class FlyleafPlayer : IVideoPlayer, IVideoSurface, IPlaybackControls
{
    // The pinned Flyleaf engine registers players by an ID allocated in its constructor.
    // Protect registration and native teardown only. Opening sources and playback remain independent.
    private static readonly Lock EngineLifetime = new();
    private readonly Lock gate = new();
    private readonly Channel<Action<EnginePlayer>> commands = Channel.CreateUnbounded<Action<EnginePlayer>>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource lifetime = new();
    private readonly Task worker;
    private readonly string deviceLanguage = CultureInfo.CurrentUICulture.Name;
    private EnginePlayer? engine;
    private bool closing, ready, userSeek, paused;
    private volatile bool buffering;
    private bool? seekable;
    private SeekResult? lastSeek;
    private int? seeking;
    private long? pendingSeek;
    private long confirmedTicks;
    private long? rejectedTicks;
    private double volume;
    private string? error;
    private readonly TimeSpan start;
    private readonly bool textCaptions;
    private readonly PlaybackPreferences? settings;

    public string Source { get; }
    public int Width { get; }
    public int Height { get; }

    public FlyleafPlayer(string source, int width, int height, TimeSpan start = default, bool paused = false,
        double volume = 100, TrackLanguages? languages = null, bool textCaptions = false,
        PlaybackPreferences? preferences = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        if (source.Contains('\0')) throw new ArgumentException("Invalid media path.", nameof(source));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        (Source, Width, Height) = (source, width, height);
        this.start = start < TimeSpan.Zero ? TimeSpan.Zero : start;
        this.paused = paused;
        this.textCaptions = textCaptions;
        settings = preferences;
        this.volume = ClampVolume(volume);
        worker = Task.Run(() => RunAsync(languages));
    }

    public PlaybackSnapshot Snapshot
    {
        get
        {
            lock (gate)
            {
                if (engine is not { } p || !ready || closing)
                    return new(start, default, false, paused, false, volume, error);
                var seekingNow = pendingSeek.HasValue || seeking.HasValue;
                // CurTime jumps as soon as a seek is queued. A rejected seek can also leave
                // that clock unchanged until the next frame. Never present either as playback.
                var ticks = Math.Max(0, p.CurTime);
                if (!seekingNow && ticks != rejectedTicks)
                {
                    rejectedTicks = null;
                    confirmedTicks = ticks;
                }
                var ended = p.Status == Status.Ended && !seekingNow && !rejectedTicks.HasValue;
                var failure = error ?? (p.Status == Status.Failed || !string.IsNullOrEmpty(p.LastError)
                    ? "Playback was interrupted. Try another source." : null);
                return new(TimeSpan.FromTicks(confirmedTicks), TimeSpan.FromTicks(Math.Max(0, p.Duration)),
                    true, ended || p.Status == Status.Paused, ended, volume, failure)
                {
                    AudioLanguage = audioLanguage, HasUserSeek = userSeek,
                    IsSeekable = seekable == true, LastSeek = lastSeek,
                    IsSeeking = seekingNow,
                    IsBuffering = buffering || seekingNow
                };
            }
        }
    }

    public void SetPaused(bool value)
    {
        lock (gate)
        {
            if (closing) return;
            paused = value;
            if (!ready) return;
            Post(p =>
            {
                if (value) p.Pause();
                else if (p.Status == Status.Ended) p.SeekAccurate(0);
                else p.Play();
            });
        }
    }

    public void Seek(TimeSpan position)
    {
        lock (gate)
        {
            if (closing || seekable == false) return;
            if (!pendingSeek.HasValue) Post(p =>
            {
                int ms;
                lock (gate)
                {
                    // The request might have been queued before the demuxer opened.
                    if (seekable != true) { pendingSeek = null; return; }
                    ms = (int)Math.Clamp(pendingSeek.GetValueOrDefault(), 0, int.MaxValue);
                    pendingSeek = null;
                    seeking = ms;
                }
                p.SeekAccurate(ms);
            });
            pendingSeek = (long)position.TotalMilliseconds;
        }
    }

    private void OnSeek(object? sender, FlyleafSeekResult result)
    {
        lock (gate)
        {
            if (closing) return;
            if (seeking is { } target && (target == result.Milliseconds || result.Milliseconds < 0 && !result.Cancelled))
            {
                bool success = !result.Cancelled && result.Milliseconds >= 0;
                lastSeek = new((lastSeek?.Sequence ?? 0) + 1, TimeSpan.FromMilliseconds(target), success);
                seeking = null;
                if (success)
                {
                    rejectedTicks = null;
                    userSeek = true;
                    lastFrame = -1;
                }
                else rejectedTicks = engine?.CurTime;
            }
            if (result.Cancelled) return;
            ready = true;
            if (!paused) Post(p => { if (p.Status == Status.Paused) p.Play(); });
        }
    }

    public void SetVolume(double value)
    {
        lock (gate)
        {
            volume = ClampVolume(value);
            Post(p => p.Audio.Volume = (int)Math.Round(volume));
        }
    }

    private static double ClampVolume(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, 0, 150) : throw new ArgumentOutOfRangeException(nameof(value));

    private void Post(Action<EnginePlayer> action) => commands.Writer.TryWrite(action);

    private static unsafe bool CanSeek(EnginePlayer p)
    {
        var context = p.MainDemuxer.FormatContext;
        return !p.IsLive && (context == null || context->pb == null || (int)context->pb->seekable != 0);
    }

    private async Task RunAsync(TrackLanguages? languages)
    {
        EnginePlayer? player = null;
        var ct = lifetime.Token;
        try
        {
            ct.ThrowIfCancellationRequested();
            FlyleafRuntime.EnsureStarted();
            ct.ThrowIfCancellationRequested();
            var config = new Config();
            config.Playback.AutoPlay = false;
            config.Video.ClearScreen = false;
            config.Video.DecoderThreads = Math.Min(8, Environment.ProcessorCount);
            config.Subtitles.SearchLocal = false;
            config.Subtitles.SearchOnline = false;
            lock (EngineLifetime)
            {
                ct.ThrowIfCancellationRequested();
                player = new EnginePlayer(config);
            }
            // Unregister before the finally block frees the decoder. Disposal of the
            // registration also waits for a cancellation already running on another thread.
            using var interrupt = ct.UnsafeRegister(static state => ((EnginePlayer)state!).CancelCurrentOperation(), player);
            lock (gate)
            {
                engine = player;
                player.Audio.Volume = (int)Math.Round(volume);
            }
            ct.ThrowIfCancellationRequested();
            player.SeekResultCompleted += OnSeek;
            player.BufferingStarted += (_, _) => buffering = true;
            player.BufferingCompleted += (_, _) => buffering = false;
            SetupOutput(player);
            // Without a render endpoint Flyleaf schedules asynchronous audio disable during open.
            // Start with the video clock instead of racing that teardown on the first Play.
            audioOutput = !Engine.Audio.Failed;
            var opened = player.Open(Source, defaultAudio: audioOutput, defaultSubtitles: false);
            ct.ThrowIfCancellationRequested();
            if (!opened.Success || !player.CanPlay)
                throw new InvalidOperationException("No playable media.");
            PrepareTracks(player, languages);
            ct.ThrowIfCancellationRequested();
            var canSeek = CanSeek(player);
            bool beginPaused, queuedSeek;
            lock (gate)
            {
                seekable = canSeek;
                beginPaused = paused;
                queuedSeek = canSeek && pendingSeek.HasValue;
                if (!canSeek || !queuedSeek && start == TimeSpan.Zero && !paused) ready = true;
            }
            // A seek issued while opening already supplies the initial frame. Avoid decoding a
            // second (often zero) position and letting its callback start playback prematurely.
            if (!queuedSeek)
            {
                if (canSeek && (start != TimeSpan.Zero || beginPaused))
                    player.SeekAccurate((int)Math.Min(start.TotalMilliseconds, int.MaxValue));
                else if (!beginPaused) player.Play();
                else player.Seek(0);
            }
            await foreach (var command in commands.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                command(player);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception)
        {
            // Native errors can contain signed media URLs. Keep them out of user-visible state.
            lock (gate)
                if (!closing) error = "Could not play this source. Check the file or choose another stream.";
        }
        finally
        {
            commands.Writer.TryComplete();
            lock (gate)
            {
                ready = false;
                engine = null;
            }
            if (player != null)
            {
                player.SeekResultCompleted -= OnSeek;
                ReleaseOutput();
                lock (EngineLifetime) player.Dispose();
            }
            if (brightnessEdited) settings?.SaveBrightness(Brightness);
            secondaryRequest?.Cancel();
            try { await secondaryLoad.ConfigureAwait(false); }
            finally { secondaryRequest?.Dispose(); }
        }
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public ValueTask DisposeAsync()
    {
        lock (gate)
        {
            if (closing) return new(worker);
            closing = true;
        }
        // Cancelling a native open can synchronously invoke a seek callback that also uses gate.
        lifetime.Cancel();
        commands.Writer.TryComplete();
        return FinishAsync();
    }

    private async ValueTask FinishAsync()
    {
        try { await worker.ConfigureAwait(false); }
        finally { lifetime.Dispose(); }
    }
}

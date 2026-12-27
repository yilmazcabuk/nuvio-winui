using System.Numerics;
using System.Runtime.InteropServices;
using Nuvio.Application.Party;
using Nuvio.Application.Player;
using Nuvio.Domain.Playback;

namespace Nuvio.Media.Player;

/// <summary>Renders into a reusable pair of software buffers, leaving UI composition to the caller.</summary>
public sealed class MpvPlayer : IVideoPlayer, IPartyRatePlayer
{
    private readonly Lock _gate = new();
    private readonly AutoResetEvent _wake;
    private readonly Task _worker;
    private PlaybackSnapshot _snapshot;
    private byte[] _front;
    private bool _hasFrame;
    private bool _stopping;
    private TimeSpan? _seek;
    private double? _volume;
    private double? _rate;
    private bool? _pause;

    public int Width { get; }
    public int Height { get; }

    public PlaybackSnapshot Snapshot
    {
        get { lock (_gate) return _snapshot; }
    }

    public MpvPlayer(string source, int width, int height, TimeSpan start = default, bool paused = false,
        double volume = 100, TrackLanguages? languages = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        if (source.Contains('\0')) throw new ArgumentException("Invalid media path.", nameof(source));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        Width = width;
        Height = height;
        _snapshot = new PlaybackSnapshot(
            start < TimeSpan.Zero ? TimeSpan.Zero : start, TimeSpan.Zero, false, paused, false, ClampVolume(volume), null);
        _front = GC.AllocateArray<byte>(checked(width * height * 4), pinned: true);
        _wake = new AutoResetEvent(false);
        _worker = Task.Factory.StartNew(() => Play(source, languages), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    public void SetPaused(bool paused)
    {
        lock (_gate)
        {
            if (_stopping) return;
            if (!paused && _snapshot.IsEnded) _seek ??= TimeSpan.Zero;
            _pause = paused;
            _wake.Set();
        }
    }

    public void Seek(TimeSpan position)
    {
        lock (_gate)
        {
            if (_stopping) return;
            _seek = position < TimeSpan.Zero ? TimeSpan.Zero : position;
            _wake.Set();
        }
    }

    public void SetRate(double rate)
    {
        lock (_gate)
        {
            if (_stopping || !double.IsFinite(rate)) return;
            _rate = Math.Clamp(rate, 0.2, 4.2);
            _wake.Set();
        }
    }

    public void SetVolume(double volume)
    {
        lock (_gate)
        {
            if (_stopping) return;
            _volume = ClampVolume(volume);
            _wake.Set();
        }
    }

    private static double ClampVolume(double volume) =>
        double.IsFinite(volume) ? Math.Clamp(volume, 0, 150) : throw new ArgumentOutOfRangeException(nameof(volume));

    public bool TryCopyFrame(Span<byte> destination)
    {
        lock (_gate)
        {
            if (_stopping || !_hasFrame) return false;
            if (destination.Length < _front.Length)
                throw new ArgumentException("Expected four bytes per pixel.", nameof(destination));

            // mpv's bgr0 leaves alpha unspecified. Set it while copying to avoid a second frame pass.
            var pixels = MemoryMarshal.Cast<byte, uint>(_front.AsSpan());
            var output = MemoryMarshal.Cast<byte, uint>(destination);
            var alpha = new Vector<uint>(0xff000000);
            int i = 0;
            for (; i <= pixels.Length - Vector<uint>.Count; i += Vector<uint>.Count)
                (new Vector<uint>(pixels[i..]) | alpha).CopyTo(output[i..]);
            for (; i < pixels.Length; i++) output[i] = pixels[i] | 0xff000000;
            _hasFrame = false;
            return true;
        }
    }

    private void Play(string source, TrackLanguages? languages)
    {
        try
        {
            var back = GC.AllocateArray<byte>(_front.Length, pinned: true);
            var state = Snapshot;
            using var session = new MpvSession();
            session.Open(source, state, _wake, languages);
            // The requested start is a hint. Only time-pos can confirm that mpv reached it.
            state = state with { Position = TimeSpan.Zero };
            TimeSpan? userSeek = null;
            while (true)
            {
                state = session.ReadEvents(state);
                // An accepted seek command may still fail on a stream without byte ranges.
                // Wait for an observed position near the target (allow sparse video frames).
                if (userSeek is { } target && Math.Abs((state.Position - target).TotalMilliseconds) <= 500)
                {
                    state = state with { HasUserSeek = true };
                    userSeek = null;
                }
                bool rendered = session.RenderFrame(back, Width, Height);
                TimeSpan? seek;
                double? volume;
                double? rate;
                bool? pause;
                lock (_gate)
                {
                    if (_stopping) return;
                    _snapshot = state;
                    if (rendered)
                    {
                        (_front, back) = (back, _front);
                        _hasFrame = true;
                    }
                    // Keep just the latest user intent during loading or rapid scrubbing.
                    seek = state.IsReady ? _seek : null;
                    if (state.IsReady) _seek = null;
                    (pause, _pause) = (_pause, null);
                    (volume, _volume) = (_volume, null);
                    (rate, _rate) = (_rate, null);
                }

                if (seek.HasValue)
                {
                    session.Seek(seek.Value);
                    userSeek = seek.Value;
                }
                if (pause.HasValue) session.SetPaused(pause.Value);
                if (volume.HasValue) session.SetVolume(volume.Value);
                if (rate.HasValue) session.SetRate(rate.Value);
                _wake.WaitOne();
            }
        }
        catch (Exception error)
        {
            lock (_gate)
                _snapshot = _snapshot with { IsPaused = true, IsReady = false, Error = error.Message };
        }
        finally
        {
            lock (_gate)
            {
                _stopping = true;
                _wake.Dispose();
            }
        }
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (!_stopping)
            {
                _stopping = true;
                _wake.Set();
            }
        }
        return new ValueTask(_worker);
    }
}

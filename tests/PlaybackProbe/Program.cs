using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using FlyleafLib.MediaPlayer;
using Nuvio.Media.Player;

// Diagnostics for the pinned adapter. No URLs, player text, device identifiers or profile state leave the process.
if (args.Length != 2 || !File.Exists(args[0]) || !int.TryParse(args[1], out int count) || count is < 1 or > 512)
    throw new ArgumentException("Supply a local test clip and 1 to 512 cycles.");
using var process = Process.GetCurrentProcess();
var released = new List<WeakReference>();
var engines = new List<WeakReference>();
var elapsed = Stopwatch.StartNew();
for (int i = 0; i < count; i++)
{
    var start = Stopwatch.StartNew();
    await using var video = new FlyleafPlayer(Path.GetFullPath(args[0]), 1280, 720, paused: true, volume: 0);
    await WaitAsync(() => video.Snapshot is { IsReady: true, IsPaused: true });
    var engine = Engine(video);
    var av = new ConcurrentQueue<double>();
    var steps = new List<double>();
    engine.Audio.SamplesAdded += (_, frame) =>
    {
        if (engine.CurTime < TimeSpan.TicksPerSecond || engine.AudioDecoder.SampleBytes == 0) return;
        // Audio sample submission includes the incoming frame. Estimate the head of the XAudio2 queue.
        var ticks = frame.Timestamp + frame.dataLen / engine.AudioDecoder.SampleBytes *
            engine.AudioDecoder.SampleRateTimebase - QueuedAudio(engine.Audio) - engine.CurTime;
        av.Enqueue(ticks / TimeSpan.TicksPerMillisecond);
    };
    if (i == 0)
        Console.WriteLine($"GPU={engine.Renderer.GPUAdapter?.Description} hardware={video.HardwareEnabled} " +
            $"HDR output={video.HdrActive} NVIDIA VSR support={video.SuperResolutionSupported}");
    var ready = start.ElapsedMilliseconds;
    double previous = 0;
    uint lastPresent = 0;
    long previousSample = 0;
    var cadence = new List<double>();
    video.SetPaused(false);
    var until = i == 0 ? Math.Min(6, video.Snapshot.Duration.TotalSeconds * .8) : .25;
    await WaitAsync(() =>
    {
        var now = video.Snapshot.Position.TotalMilliseconds;
        if (now >= 1000 && now != previous)
        {
            if (previous != 0) steps.Add(now - previous);
            previous = now;
        }
        if (now >= 1000)
        {
            var count = engine.Renderer.SwapChain.GetFrameStatistics().PresentCount;
            if (lastPresent != count && count > 0)
            {
                long sample = Stopwatch.GetTimestamp();
                if (lastPresent != 0) cadence.Add(Stopwatch.GetElapsedTime(previousSample, sample).TotalMilliseconds);
                previousSample = sample;
                lastPresent = count;
            }
        }
        return now >= until * 1000;
    });
    if (i == 0)
    {
        Console.WriteLine($"CPU frame misses={Missed(engine)} DWM present count={engine.Renderer.SwapChain.GetFrameStatistics().PresentCount}");
        Summarize("Estimated audio head minus video clock", av);
        Summarize("Video timestamp steps", steps);
        Summarize("Observed changes in DXGI present count", cadence);
    }
    long before = start.ElapsedMilliseconds;
    await video.DisposeAsync();
    long close = start.ElapsedMilliseconds - before;
    released.Add(new(video));
    engines.Add(new(engine));
    if (FlyleafLib.Engine.Players.Count != 0) throw new InvalidOperationException("Player still registered.");
    if ((i + 1) % 8 == 0)
    {
        // Diagnostics only. Separate retention from resources waiting for finalization.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        await Task.Delay(350);
        var adaptersAlive = released.SkipLast(1).Count(reference => reference.IsAlive);
        var enginesAlive = engines.SkipLast(1).Count(reference => reference.IsAlive);
        Console.WriteLine($"Prior adapters still reachable: {adaptersAlive}, engines: {enginesAlive}");
    }
    process.Refresh();
    Console.WriteLine($"{i + 1}: ready={ready}ms close={close}ms " +
        $"handles={process.HandleCount} RSS={process.WorkingSet64 / 1048576}MiB");

    async Task WaitAsync(Func<bool> done)
    {
        while (!done())
        {
            if (video.Snapshot.Error != null || start.Elapsed.TotalSeconds >= 20)
                throw new InvalidOperationException("Playback stalled or failed.");
            await Task.Delay(4);
        }
    }
}

if (count >= 16)
{
    // Give the driver and engine time to retire buffers after sustained playback.
    await Task.Delay(TimeSpan.FromSeconds(12));
    process.Refresh();
    Console.WriteLine($"Idle after {elapsed.Elapsed.TotalSeconds:F1}s: handles={process.HandleCount} " +
        $"RSS={process.WorkingSet64 / 1048576}MiB CPU={process.TotalProcessorTime.TotalSeconds:F1}s " +
        $"registered={FlyleafLib.Engine.Players.Count} peak={process.PeakWorkingSet64 / 1048576}MiB");
}

static void Summarize(string metric, IEnumerable<double> data)
{
    var values = data.Order().ToArray();
    if (values.Length == 0) { Console.WriteLine($"{metric} unavailable"); return; }
    Console.WriteLine($"{metric} n={values.Length} median={values[values.Length / 2]:F1}ms " +
        $"p95 abs={values.Select(Math.Abs).Order().ElementAt((int)(values.Length * .95)):F1}ms");
}

// Keep engine-specific diagnostics out of the shipping player interfaces.
[UnsafeAccessor(UnsafeAccessorKind.Field, Name = "engine")]
static extern ref Player Engine(FlyleafPlayer player);

[UnsafeAccessor(UnsafeAccessorKind.Field, Name = "framesFailed")]
static extern ref uint Missed(Player player);

[UnsafeAccessor(UnsafeAccessorKind.Method, Name = "GetBufferedDuration")]
static extern long QueuedAudio(Audio audio);

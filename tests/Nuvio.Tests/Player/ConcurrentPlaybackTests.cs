using FlyleafLib;
using Nuvio.Media.Player;

namespace Nuvio.Tests.Player;

// Deliberately overlap real decoders inside one fixture so no other test can change the engine registry.
[Collection(nameof(FlyleafEngineCollection))]
public sealed class ConcurrentPlaybackTests
{
    private static FlyleafPlayer Open() => new(Path.Combine(AppContext.BaseDirectory, "Fixtures", "resume.mp4"),
        320, 180, paused: true, volume: 0);

    [Fact]
    public async Task ClosingTwoPlayersDuringSeeksPreservesTheRemainingRenderer()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        await using var remaining = Open();
        await using var first = Open();
        await using var second = Open();
        await Task.WhenAll(WaitForFrame(remaining, 1), WaitForFrame(first, 2), WaitForFrame(second, 3));
        Assert.Equal(3, Engine.Players.Select(player => player.PlayerId).Distinct().Count());

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closing = Task.WhenAll(CloseDuringSeek(first), CloseDuringSeek(second), CloseDuringSeek(first));
        remaining.SetPaused(false);
        start.SetResult();
        await closing.WaitAsync(ct);

        Assert.Single(Engine.Players);
        foreach (var closed in new[] { first, second })
        {
            closed.VisitOutput(handle => Assert.Equal(0, handle));
            Assert.False(closed.Snapshot.IsReady);
            Assert.False(closed.TryCopyFrame([]));
        }
        var after = remaining.Snapshot.Position;
        while (remaining.Snapshot.Position <= after)
        {
            Assert.Null(remaining.Snapshot.Error);
            await Task.Delay(20, ct);
        }
        remaining.SetPaused(true);
        await WaitForFrame(remaining, 15);
        await remaining.DisposeAsync();
        Assert.Empty(Engine.Players);

        async Task CloseDuringSeek(FlyleafPlayer video)
        {
            await start.Task;
            video.Seek(TimeSpan.FromSeconds(75));
            video.Resize(640, 360, 1, 1, false);
            await video.DisposeAsync();
        }

        async Task WaitForFrame(FlyleafPlayer video, int seconds)
        {
            var pixels = new byte[video.Width * video.Height * 4];
            video.Seek(TimeSpan.FromSeconds(seconds));
            while (true)
            {
                var state = video.Snapshot;
                Assert.Null(state.Error);
                if (state is { IsReady: true, IsPaused: true, HasUserSeek: true } &&
                    Math.Abs(state.Position.TotalSeconds - seconds) < .5 && video.TryCopyFrame(pixels))
                {
                    Assert.InRange(pixels[0], 165, 175);
                    Assert.Equal(255, pixels[3]);
                    return;
                }
                await Task.Delay(20, ct);
            }
        }
    }
}

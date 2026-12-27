using System.Runtime.CompilerServices;
using FlyleafLib;
using Nuvio.Domain.Playback;
using Nuvio.Media.Player;

namespace Nuvio.Tests.Player;

// All real playback fixtures share Flyleaf's process-wide engine, audio endpoint and GPU.
[CollectionDefinition(nameof(FlyleafEngineCollection))]
public sealed class FlyleafEngineCollection;

[Collection(nameof(FlyleafEngineCollection))]
public sealed class SilentEndpointTests
{
    [Fact]
    public async Task NoRenderEndpointPreservesVideoClockAndTrackPreference()
    {
        FlyleafRuntime.EnsureStarted();
        bool previous = Engine.Audio.Failed;
        try
        {
            SetFailed(Engine.Audio, true);
            var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "languages.mp4");
            await using var video = new FlyleafPlayer(path, 320, 180, paused: true, volume: 0,
                languages: new TrackLanguages("cs", "none"));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await UntilAsync(() => video.Snapshot.IsReady && video.Snapshot.IsPaused);
            Assert.Equal("ces", video.Snapshot.AudioLanguage);
            Assert.False(Native(video).Audio.IsOpened);
            video.SelectAudio(video.AudioTracks[0].Id);
            video.SetPaused(false);
            await UntilAsync(() => video.Snapshot.AudioLanguage == "eng" && video.Snapshot.Position.TotalMilliseconds > 200);
            Assert.False(Native(video).Audio.IsOpened);

            async Task UntilAsync(Func<bool> ready)
            {
                while (!ready())
                {
                    Assert.Null(video.Snapshot.Error);
                    await Task.Delay(10, timeout.Token);
                }
            }
        }
        finally { SetFailed(Engine.Audio, previous); }
    }

    // The pinned engine exposes device discovery as a process singleton. Only this serial test mutates it.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Failed")]
    private static extern void SetFailed(AudioEngine engine, bool value);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "engine")]
    private static extern ref FlyleafLib.MediaPlayer.Player Native(FlyleafPlayer video);
}

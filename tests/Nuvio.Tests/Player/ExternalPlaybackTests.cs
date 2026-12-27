using Nuvio.Application.Playback;

namespace Nuvio.Tests.Player;

public sealed class ExternalPlaybackTests
{
    [Theory]
    [InlineData(@"D:\video\Show File.MKV", false, true)]
    [InlineData(@"D:\video\Show File.mkv", true, false)]
    [InlineData(@"D:\agent.exe", false, false)]
    [InlineData(@"D:\agent.exe:video.mp4", false, false)]
    [InlineData(@"\\server\share\Show.mp4", false, false)]
    [InlineData("https://example.test/movie.mp4?token=private", true, false)]
    [InlineData("http://localhost/stream.mp4", false, false)]
    public void OnlyLocalMediaReachesThePicker(string source, bool catalog, bool expected)
    {
        var request = new PlaybackRequest(new(1, source, source, "video") { IsCatalog = catalog }, source);
        Assert.Equal(expected, ExternalPlayback.Available(request));
        Assert.False(ExternalPlayback.Available(new(new(1, "other title", source, "video"), source)));
    }
}

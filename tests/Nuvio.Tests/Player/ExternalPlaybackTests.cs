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
    public async Task OnlyLocalMediaReachesThePicker(string source, bool catalog, bool expected)
    {
        var picker = new CancelPicker();
        var request = new PlaybackRequest(new(1, source, source, "video") { IsCatalog = catalog }, source);
        Assert.Equal(expected, ExternalPlayback.Available(request));
        Assert.False(await new ExternalPlayback(picker).OpenAsync(request));
        Assert.Equal(expected ? source : null, picker.Path);
    }

    private sealed class CancelPicker : IVideoFileLauncher
    {
        public string? Path { get; private set; }
        public Task<bool> ChoosePlayerAsync(string path)
        {
            Path = path;
            return Task.FromResult(false);
        }
    }
}

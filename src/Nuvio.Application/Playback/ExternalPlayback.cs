using Nuvio.Domain.Library;

namespace Nuvio.Application.Playback;

public interface IVideoFileLauncher
{
    Task<bool> ChoosePlayerAsync(string path);
}

public sealed class ExternalPlayback(IVideoFileLauncher launcher)
{
    // Only user-selected local videos can leave Nuvio. Never forward expiring provider or server URLs.
    public static bool Available(PlaybackRequest request)
    {
        var path = request.Source;
        return !request.Session.IsCatalog && path == request.Session.VideoId &&
            path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/' &&
            !path.AsSpan(2).Contains(':') && !path.Any(char.IsControl) && LocalVideo.SupportedExtensions.Any(
                extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
    }

    public Task<bool> OpenAsync(PlaybackRequest request) =>
        Available(request) ? launcher.ChoosePlayerAsync(request.Source) : Task.FromResult(false);
}

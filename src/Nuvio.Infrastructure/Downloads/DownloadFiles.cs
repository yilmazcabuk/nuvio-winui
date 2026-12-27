using Nuvio.Application.Downloads;
using Nuvio.Domain.Settings;

namespace Nuvio.Infrastructure.Downloads;

/// <summary>Only a generated identifier, never a server-supplied name, chooses a local file.</summary>
internal sealed class DownloadFiles(string directory, int slot)
{
    public string Root { get; } = Path.GetFullPath(Path.Combine(directory, $"downloads-{slot}"));

    public void EnsureDirectory()
    {
        if ((Directory.CreateDirectory(Root).Attributes & FileAttributes.ReparsePoint) != 0)
            throw new DownloadException("Choose a local downloads folder.");
    }

    public string Video(Guid id) => Child($"{id:N}.mp4");

    public string Caption(Guid id, string language)
    {
        if (!PlaybackLanguages.IsSubtitle(language) || language is "none" or "device" or "forced")
            throw new DownloadException("Choose a subtitle language.");
        return Child($"{id:N}.{language}.srt");
    }

    public string Child(string file)
    {
        var path = Path.Combine(Root, file);
        if (new FileInfo(path).LinkTarget != null)
            throw new DownloadException("A link in the downloads folder cannot be used.");
        return path;
    }

    public void Delete(Guid id)
    {
        File.Delete(Video(id));
        foreach (var file in Directory.EnumerateFiles(Root, $"{id:N}.*.srt"))
            File.Delete(file);
    }
}

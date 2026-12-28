using Nuvio.Domain.Streams;

namespace Nuvio.Application.Streams;

public sealed record SubtitleRequest(string Type, string VideoId, StreamOption? Stream = null)
{
    public override string ToString() => $"{Type} subtitles";
}

// Subtitle URLs can contain an add-on's private configuration or a signed download link.
public sealed record AddonSubtitle(string Url, string Language, string? Label = null)
{
    public override string ToString() => Language;
}

public interface IAddonSubtitleProvider
{
    Task<IReadOnlyList<AddonSubtitle>> SubtitlesAsync(string manifest, SubtitleRequest request, CancellationToken ct);
}

public interface IAddonSubtitleFiles : IAsyncDisposable
{
    Task<string> DownloadAsync(AddonSubtitle subtitle, CancellationToken ct);
}

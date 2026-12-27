namespace Nuvio.Domain.Metadata;

public sealed record Trailer(string? Video, string? YouTubeId)
{
    public static Trailer? YouTube(string? id) =>
        id is { Length: 11 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? new(null, id) : null;

    public override string ToString() => "Trailer";
}

using System.Globalization;
using System.Text.Json;
using Nuvio.Application.Streams;
using Nuvio.Domain.Library;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Streams;

namespace Nuvio.Infrastructure.Streams;

public sealed partial class AddonStreamProvider : IAddonSubtitleProvider
{
    public async Task<IReadOnlyList<AddonSubtitle>> SubtitlesAsync(
        string manifest, SubtitleRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var type = SubtitleCapabilities.NormalizeType(request.Type);
        if (type == null || !AddonPayload.ValidId(request.VideoId) || request.VideoId is "." or ".." ||
            Path.IsPathFullyQualified(request.VideoId))
            throw new StreamDiscoveryException("The add-on needs a valid movie or episode identifier.");

        var extra = SubtitleExtras(request.Stream);
        if (extra.Length != 0)
        {
            try
            {
                var matches = await ReadAsync(extra).ConfigureAwait(false);
                if (matches.Count > 0) return matches;
            }
            catch (StreamDiscoveryException ex) when (ex.StatusCode is 400 or 404 or 405 or 414 or 422)
            {
                // Some providers only implement the base video ID route.
            }
            ct.ThrowIfCancellationRequested();
        }
        return await ReadAsync("").ConfigureAwait(false);

        Task<IReadOnlyList<AddonSubtitle>> ReadAsync(string suffix) =>
            RequestAsync(Resource(manifest, "subtitles", type, request.VideoId, suffix), AddonPayload.Subtitles, ct);
    }

    private static string SubtitleExtras(StreamOption? stream)
    {
        // Only forward explicit release hints. Never derive a filename from a signed playback URL.
        if (stream == null) return "";
        var fields = new List<string>(3);
        if (stream.VideoHash is { Length: 16 } hash && hash.All(char.IsAsciiHexDigit))
            fields.Add("videoHash=" + hash);
        if (stream.VideoSize is long size && size > 0)
            fields.Add("videoSize=" + size.ToString(CultureInfo.InvariantCulture));
        if (stream.Filename is { Length: > 0 and <= 255 } name && !name.Any(char.IsControl) &&
            name.IndexOfAny(['/', '\\', ':', '?', '#', '=', '%', '|', '@']) < 0 &&
            LocalVideo.Supports(Path.GetExtension(name)))
            fields.Add("filename=" + Uri.EscapeDataString(name));
        return fields.Count == 0 ? "" : "/" + string.Join('&', fields);
    }
}

internal static partial class AddonPayload
{
    internal static IReadOnlyList<AddonSubtitle> Subtitles(JsonElement root)
    {
        if (Value(root, "error").ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.False))
            throw new StreamDiscoveryException("The add-on could not load subtitles.");
        var results = new List<AddonSubtitle>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in Rows(root, "subtitles"))
        {
            if (!AddonStreamProvider.TryGetDirectUrl(Text(item, "url"), out var url) ||
                Unsupported(item) || !seen.Add(url)) continue;
            var label = CaptionLabel(item, "label") ?? CaptionLabel(item, "name");
            var language = CaptionLabel(item, "lang") ?? CaptionLabel(item, "language") ??
                CaptionLabel(item, "languageCode") ?? CaptionLabel(item, "locale");
            var tag = ContentLanguage.Normalize(language ?? label) ?? language ?? "und";
            label ??= ReleaseLabel(item, "movieReleaseName") ?? ReleaseLabel(item, "subtitleFileName");
            results.Add(new(url, tag, label));
            if (results.Count == 500) break;
        }
        return results;

        static string? CaptionLabel(JsonElement row, string key) =>
            Label(row, key) is { Length: <= 128 } value && !value.Any(char.IsControl) ? value : null;

        static string? ReleaseLabel(JsonElement row, string key)
        {
            if (Label(row, key) is not { } value || value.IndexOfAny(['?', '#', '=', '%']) >= 0) return null;
            var name = value[(value.LastIndexOfAny(['/', '\\']) + 1)..].Trim();
            return name.Length is > 0 and <= 255 && !name.Any(char.IsControl) ? name : null;
        }
    }
}

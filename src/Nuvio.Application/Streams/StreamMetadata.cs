using System.Globalization;
using System.Text.RegularExpressions;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Streams;

/// <summary>Best-effort comparison fields from the provider's display text and file hints.</summary>
public sealed partial record StreamMetadata(
    int? Resolution, string Source, string LanguageCode, string Audio, long? SizeBytes, int? Peers,
    string Provider, string Service, string Indexer, string Codec, string Release, string Flags)
{
    public string Language => LanguageCode.Length == 0 ? "" :
        CultureInfo.GetCultureInfo(LanguageCode.Split('-')[0]).EnglishName;

    // Estimate source fidelity independently of advertised pixel count and file size.
    public int? SourceQuality => Source switch
    {
        "Remux" => 14,
        "BluRay" => 13,
        "WEB-DL" => 12,
        "BDRip" => 11,
        "BRRip" => 10,
        "WEBRip" => 9,
        "DCPRip" => 8,
        "HDTV" => 7,
        "HDRip" => 6,
        "DVDRip" => 5,
        "Screener" => 4,
        "TeleCine" => 3,
        "TeleSync" => 2,
        "CAM" => 1,
        _ => null
    };

    // Match each preferred audio tag before falling back to its neutral language.
    public int? AudioPriority(IReadOnlyList<string> targets)
    {
        if (LanguageCode.Length == 0) return null;
        for (var i = 0; i < targets.Count; i++)
        {
            if (targets[i] == LanguageCode) return i * 2;
            if (targets[i].StartsWith(LanguageCode + "-", StringComparison.Ordinal)) return i * 2 + 1;
        }
        return targets.Count * 2;
    }

    public string Size => SizeBytes switch
    {
        null => "",
        >= 1L << 40 => $"{SizeBytes / (double)(1L << 40):0.##} TB",
        >= 1L << 30 => $"{SizeBytes / (double)(1L << 30):0.##} GB",
        >= 1L << 20 => $"{SizeBytes / (double)(1L << 20):0.##} MB",
        >= 1024 => $"{SizeBytes / 1024d:0.##} KB",
        _ => $"{SizeBytes} B"
    };

    public static StreamMetadata Parse(StreamOption option)
    {
        // Signed playback URLs are private and are never a source of metadata.
        var name = DisplayText(option.Name);
        var description = DisplayText(option.Description);
        var filename = option.Filename is { Length: > 0 and <= 255 } file && !file.Any(char.IsControl) &&
            file.IndexOfAny(['/', '\\', ':', '?', '#', '=', '%', '|', '@']) < 0 ? file.Trim() : "";
        var service = ServiceTag().Match(name);
        name = name[service.Length..].TrimStart();
        var labels = $"{name}\n{description}";
        if (filename.Length > 0 && !labels.Contains(filename, StringComparison.OrdinalIgnoreCase))
            labels += "\n" + filename;
        var text = $"{name} {filename} {description}".Replace('_', ' ');
        var resolution = VideoTag().Match(text);
        var source = SourceTag().Match(text);
        var height = Pixels(resolution);
        var type = source.Groups.Skip<Group>(1).FirstOrDefault(g => g.Success)?.Name ?? "";
        if (type == "BluRay" && RemuxTag().IsMatch(text)) type = "Remux";
        var count = PeerTag().Match(labels).Groups[1].Value.Replace(",", "");
        int? peers = int.TryParse(count, out var number) ? number : null;
        var size = ReportedSize().Match(labels);
        var bytes = ReadSize(size.Success ? size : FileSize().Match(text));
        var indexer = IndexTag().Match(labels).Groups[1].Value;
        var provider = ProviderName(name, resolution, source, description);
        var flags = FlagTag().Matches(labels).Select(m => RegionCode(m.Groups[1].Value)).Distinct();

        // Remove only the metadata we could extract. Keep release names, codec tags and provider notes intact.
        var release = FlagTag().Replace(labels, "");
        if (peers.HasValue) release = PeerTag().Replace(release, "", 1);
        if (bytes.HasValue && size.Success) release = ReportedSize().Replace(release, "", 1);
        if (indexer.Length > 0) release = IndexTag().Replace(release, "", 1);
        return new(height, type == "WebDL" ? "WEB-DL" : type, ReadLanguageCode(text), AudioLabel(text),
            option.VideoSize is > 0 ? option.VideoSize : bytes, peers, provider, service.Groups[1].Value,
            indexer, CodecTag().Match(text).Value, ReleaseText(release, provider, name), string.Join(" / ", flags));
    }

    public static int? ResolutionTag(string title) => Pixels(VideoTag().Match(title.Replace('_', ' ')));

    private static int? Pixels(Match resolution) => resolution.Groups["pixels"].Value switch
    {
        "4" => 2160,
        "8" => 4320,
        var pixels when int.TryParse(pixels, out var value) => value,
        _ => null
    };

    /// <summary>Returns displayable lines of provider text, excluding URLs, paths and signed query strings.</summary>
    public static string DisplayText(string value) => string.Join("\n",
        value.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(line => !PrivatePath().IsMatch(line)));

    // Each regional indicator is a surrogate pair. Only the low surrogate changes from A to Z.
    private static string RegionCode(string flag) =>
        string.Concat((char)('A' + flag[1] - '\uDDE6'), (char)('A' + flag[3] - '\uDDE6'));

    private static string ReleaseText(string release, string provider, string fallback)
    {
        var lines = new List<string>();
        foreach (var entry in release.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var line = entry.Trim(' ', '·', '•', '|');
            if (line.Equals(provider, StringComparison.OrdinalIgnoreCase)) continue;
            if (provider.Length > 0 && line.StartsWith(provider, StringComparison.OrdinalIgnoreCase) &&
                line.Length > provider.Length && line[provider.Length] is ' ' or '|' or '·')
            {
                var rest = line[provider.Length..].Trim(' ', '-', '·', '|');
                if (line.StartsWith(provider + " · ", StringComparison.OrdinalIgnoreCase) ||
                    VideoTag().Match(rest) is { Success: true, Index: 0 } ||
                    SourceTag().Match(rest) is { Success: true, Index: 0 }) line = rest;
            }
            if (line is "" or "Direct stream" || VideoTag().Match(line).Length == line.Length ||
                SourceTag().Match(line).Length == line.Length) continue;
            if (!lines.Contains(line, StringComparer.OrdinalIgnoreCase)) lines.Add(line);
        }
        return lines.Count > 0 ? string.Join("\n", lines) : fallback;
    }

    private static string ProviderName(string name, Match resolution, Match source, string description)
    {
        // Script results put the provider in "provider · quality" rather than the name.
        var split = description.IndexOf(" · ", StringComparison.Ordinal);
        if (split is > 0 and <= 64 && VideoTag().Match(description[(split + 3)..]) is { Success: true, Index: 0 })
            return description[..split].Trim();

        var end = name.IndexOfAny(['\r', '\n', '|']);
        if (end < 0) end = name.Length;
        if (resolution.Success) end = Math.Min(end, resolution.Index);
        if (source.Success) end = Math.Min(end, source.Index);
        var label = name[..end].Trim(' ', '-', '·', '[');
        return label.Length > 64 || label is "Direct stream" or "HD" or "SD" ? "" : label;
    }

    private static string ReadLanguageCode(string text)
    {
        // A country flag can indicate the upload's region or its subtitles. Only use explicit tags.
        foreach (var word in LanguageTag().EnumerateMatches(text))
        {
            var tag = text.Substring(word.Index, word.Length);
            if (ContentLanguage.Normalize(tag) is { } code) return code;
        }
        return "";
    }

    private static string AudioLabel(string text)
    {
        if (MicTag().IsMatch(text)) return "Mic audio";
        if (DubTag().IsMatch(text)) return text.Contains("PT-BR", StringComparison.OrdinalIgnoreCase)
            ? "Brazilian dub" : "Dubbed";
        return AudioTag().Match(text).Value;
    }

    private static long? ReadSize(Match size)
    {
        if (!decimal.TryParse(size.Groups[1].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var amount)) return null;
        var power = "KMGT".IndexOf(char.ToUpperInvariant(size.Groups[2].Value[0])) + 1;
        var bytes = amount * (1L << (10 * power));
        return bytes is >= 1 and <= long.MaxValue ? (long)decimal.Round(bytes) : null;
    }

    private const RegexOptions Tags = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"\\|://|(?:^|\s)/[^\s\uD83C]|[?#][^?#\s]*=|(?:\.{1,2}|[a-z]:)/|%2f|%5c|" +
        @"/(?!\uD83C[\uDDE6-\uDDFF])[^\s/]+(?:/|\.[a-z0-9]{2,5}\b)", Tags)]
    private static partial Regex PrivatePath();

    [GeneratedRegex(@"(?:/[ \t]*)?((?:\uD83C[\uDDE6-\uDDFF]){2})")]
    private static partial Regex FlagTag();

    [GeneratedRegex(@"^\[([a-z0-9]{2,8}\+|RD|AD|PM|TB)\]\s*", Tags)]
    private static partial Regex ServiceTag();

    [GeneratedRegex(@"\b(?:(?<pixels>4320|2160|1440|1080|720|576|480|360|240)p|(?<pixels>[48])k)\b", Tags)]
    private static partial Regex VideoTag();

    private const string RemuxPattern = @"\b(?:bd|uhd)?remux\b";

    [GeneratedRegex(RemuxPattern, Tags)]
    private static partial Regex RemuxTag();

    // Named groups are the display names. The provider's own label wins over filename tokens.
    [GeneratedRegex(@"\b(?:(?<TeleSync>tele[ .-]?sync|hd[ .-]?ts|tsrip)|(?<TeleCine>tele[ .-]?cine|hd[ .-]?tc)|" +
        @"(?<CAM>(?:hd[ .-]?)?cam(?:rip)?)|(?<Screener>(?:dvd)?scr(?:eener)?)|(?<DCPRip>dcprip)|" +
        @"(?<WebDL>web[ .-]?dl)|(?<WEBRip>web[ .-]?rip)|(?<BluRay>blu[ .-]?ray)|(?<BDRip>bdrip)|" +
        @"(?<BRRip>brrip)|(?<HDTV>hdtv)|(?<HDRip>hdrip)|(?<DVDRip>dvdrip)|(?<Remux>" + RemuxPattern + @"))\b", Tags)]
    private static partial Regex SourceTag();

    [GeneratedRegex(@"\b(?:pt-br|zh-cn|zh-tw|(?-i:EN)|eng|spa|por|fre|fra|ger|deu|rus|ita|jpn|kor|hin|tur|ara|[a-z]{4,24})" +
        @"\b(?![ .-]+sub(?:s|titles?)?\b)", Tags)]
    private static partial Regex LanguageTag();

    [GeneratedRegex(@"\bmic[ .-]?audio\b", Tags)]
    private static partial Regex MicTag();

    [GeneratedRegex(@"\b(?:dub|dubbed|dublado)\b", Tags)]
    private static partial Regex DubTag();

    [GeneratedRegex(@"\b(?:AAC|E?AC-?3|DTS(?:-HD)?|DDP?|TrueHD|Atmos)(?:[ .-]?[257]\.[01])?\b", Tags)]
    private static partial Regex AudioTag();

    [GeneratedRegex(@"\b(?:x26[45]|h\.?26[45]|HEVC|AVC|AV1|VP9|XviD)\b", Tags)]
    private static partial Regex CodecTag();

    [GeneratedRegex(@"(?:👤|👥|\b(?:peers|seeds|seeders)\b)\uFE0F?[ \t:]*([0-9]{1,10}(?:,[0-9]{3}){0,3})\b", Tags)]
    private static partial Regex PeerTag();

    [GeneratedRegex(@"(?:⚙|\b(?:indexer|tracker)\b)\uFE0F?[ \t:]*([\p{L}\p{Nd}][\w.-]{0,63})", Tags)]
    private static partial Regex IndexTag();

    private const string SizePattern = @"\b([0-9]{1,12}(?:[.,][0-9]{1,5})?)\s*([KMGT])i?B\b";

    [GeneratedRegex(@"(?:💾|\bsize\b)\uFE0F?[ \t:]*" + SizePattern, Tags)]
    private static partial Regex ReportedSize();

    [GeneratedRegex(SizePattern, Tags)]
    private static partial Regex FileSize();
}

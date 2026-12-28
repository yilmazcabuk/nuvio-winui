namespace Nuvio.Windows.Artwork;

/// <summary>Public title images use the same IMDb key for the poster and backdrop.</summary>
internal static class MetahubArtwork
{
    internal static bool IsLiveMirror(Uri source, Uri target) =>
        TryParse(source.OriginalString, out _, out _, allowLogo: true) &&
        target.OriginalString == "https://live.metahub.space" + source.AbsolutePath;

    internal static string? Backdrop(string? source, bool large)
    {
        if (!TryParse(source, out var id, out var size)) return null;
        var resolution = large || size == "large" ? "large" : "medium";
        return $"https://images.metahub.space/background/{resolution}/{id}/img";
    }

    internal static string? TitleLogo(string? source) => TryParse(source, out var id, out _)
        ? $"https://images.metahub.space/logo/large/{id}/img" : null;

    private static bool TryParse(string? source, out string id, out string size, bool allowLogo = false)
    {
        id = size = "";
        if (source is not { Length: <= 96 } || !source.StartsWith("https://images.metahub.space/", StringComparison.Ordinal) ||
            source.Split('/') is not ["https:", "", "images.metahub.space", "poster" or "background" or "logo",
                "small" or "medium" or "large", var key, "img"] parts ||
            (!allowLogo && parts[3] == "logo") ||
            key.Length is < 7 or > 14 || !key.StartsWith("tt", StringComparison.Ordinal) ||
            key.AsSpan(2).ContainsAnyExceptInRange('0', '9')) return false;
        id = key;
        size = parts[4];
        return true;
    }
}

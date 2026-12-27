namespace Nuvio.Domain.Library;

public sealed record LocalVideo(string Path, string Title)
{
    public static IReadOnlyList<string> SupportedExtensions { get; } = Array.AsReadOnly<string>(
        [".mp4", ".mkv", ".mov", ".m4v", ".avi", ".webm", ".wmv", ".mpg", ".mpeg", ".ts", ".m2ts"]);

    public static bool Supports(string extension) =>
        SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);

    public bool Matches(string path) => string.Equals(Path, path, StringComparison.OrdinalIgnoreCase);
}

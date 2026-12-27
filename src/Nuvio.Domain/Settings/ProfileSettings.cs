namespace Nuvio.Domain.Settings;

public enum LibrarySort { Default, AddedDescending, AddedAscending, TitleAscending, TitleDescending }

public enum LibraryFilter { All, Watched, Unwatched }

public sealed record ProfileSettings(
    bool RotateFeatured = true,
    int RotationSeconds = 8,
    bool ShowContinueWatching = true,
    bool StartFullscreen = false,
    LibrarySort Sort = LibrarySort.Default,
    LibraryFilter Filter = LibraryFilter.All)
{
    public static IReadOnlyList<int> RotationIntervals { get; } = Array.AsReadOnly<int>([5, 8, 12, 20, 30]);

    public bool IsValid() =>
        RotationIntervals.Contains(RotationSeconds) && Enum.IsDefined(Sort) && Enum.IsDefined(Filter);

    public bool CanRotate(bool animationsEnabled) => RotateFeatured && animationsEnabled;
}

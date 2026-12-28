using Nuvio.Application.Localization;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop;

internal static class LibraryOptions
{
    internal static readonly (LibrarySort Value, string Label)[] SortChoices =
    [
        (LibrarySort.Default, UiStrings.Current[LabelKey.SettingsContinueWatchingSortModeDefault]),
        (LibrarySort.AddedDescending, UiStrings.Current[LabelKey.LibrarySortAddedDesc]),
        (LibrarySort.AddedAscending, UiStrings.Current[LabelKey.LibrarySortAddedAsc]),
        (LibrarySort.TitleAscending, UiStrings.Current[LabelKey.LibrarySortTitleAsc]),
        (LibrarySort.TitleDescending, UiStrings.Current[LabelKey.LibrarySortTitleDesc])
    ];

    internal static readonly (LibraryFilter Value, string Label)[] FilterChoices =
    [
        (LibraryFilter.All, UiStrings.Current[LabelKey.LibraryWatchedFilterAll]),
        (LibraryFilter.Watched, UiStrings.Current[LabelKey.LibraryWatchedFilterWatched]),
        (LibraryFilter.Unwatched, UiStrings.Current[LabelKey.LibraryWatchedFilterUnwatched])
    ];
}

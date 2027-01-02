using Nuvio.Application.Localization;

namespace Nuvio.Desktop;

/// <summary>Each page owns its query so navigating back restores the correct search.</summary>
internal interface ITitleBarSearch
{
    string SearchPlaceholder { get; }
    string SearchText { get; }
    void Search(string text);
    void SubmitSearch();
    bool EscapeSearch()
    {
        if (this is not IBackTarget { CanGoBack: true } page) return false;
        page.GoBack();
        return true;
    }
    event Action? SearchContextChanged { add { } remove { } }

    static string Placeholder(string scope) => $"{UiStrings.Current[LabelKey.ComposeNavSearch]} · {scope}";
    static string NoResults => $"{UiStrings.Current[LabelKey.WindowsSearchResults]} · 0";
}

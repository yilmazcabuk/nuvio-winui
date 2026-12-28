using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;

namespace Nuvio.Desktop.Settings;

public sealed partial class SettingsDialog
{
    private readonly Dictionary<string, UIElement> searchTargets = [];
    private double unfilteredOffset;

    public string SearchPlaceholder => ITitleBarSearch.Placeholder(UiStrings.Current[LabelKey.ComposeNavSettings]);
    public string SearchText { get; private set; } = "";
    public event Action? SearchContextChanged;

    public void SubmitSearch()
    {
        if (string.IsNullOrWhiteSpace(SearchText)) return;
        if (ProfileSummary.Visibility == Visibility.Visible && Sync.Visibility == Visibility.Visible)
            Sync.Focus(FocusState.Keyboard);
        else if (sectionLinks.Length > 0) Jump(sectionLinks[0], focus: true);
    }

    public void Search(string text)
    {
        if (text == SearchText) return;
        if (string.IsNullOrWhiteSpace(SearchText)) unfilteredOffset = Preferences.VerticalOffset;
        SearchText = text;
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var filtering = words.Length != 0;
        searchTargets.Clear();

        // Keep the original editors alive, including unsaved choices and disabled dependencies.
        var sync = Sync.Visibility == Visibility.Visible && Matches((string)Sync.Content);
        ProfileSummary.Visibility = Show(!filtering || sync || PreviewingChanges);
        FilterCard(AppearanceSection, AppearanceCard);
        FilterCard(HomeSection, HomeCard);
        FilterActions(ContinueWatchingSection, WatchStyles, [StyleCard, StyleWide, StylePoster]);
        FilterCard(ContinueWatchingSection, WatchCard);
        FilterCard(LibrarySection, LibraryCard);
        FilterCard(SearchSection, SearchCard);
        FilterCard(PlaybackSection, PlaybackCard);
        if (!PreviewingChanges)
        {
            if (Tracker.Child is FrameworkElement panel)
            {
                var providers = Enum.GetNames<Domain.Tracking.Tracker>().Select(panel.FindName).OfType<Button>().ToArray();
                FilterActions(TrackingSection, TrackingArea, providers, UiStrings.Current[LabelKey.SettingsTrackingServices]);
            }
            FilterActions(ProfilePreferencesSection, FileActions, [ImportButton, ExportButton, ResetButton],
                UiStrings.Current[LabelKey.SettingsFilesHint]);
        }

        foreach (var link in Links.Children.OfType<Button>())
        {
            var header = (TextBlock)FindName((string)link.Tag);
            link.Visibility = header.Visibility = Show(searchTargets.ContainsKey(header.Name));
        }
        RefreshSections();
        NoResults.Text = ITitleBarSearch.NoResults;
        NoResults.Visibility = Show(!sync && sectionLinks.Length == 0);
        if (!filtering)
        {
            searchTargets.Clear();
            Preferences.UpdateLayout();
        }
        Preferences.ChangeView(null, filtering ? 0 : unfilteredOffset, null, true);

        bool Matches(string labels) => words.All(word => CultureInfo.CurrentUICulture.CompareInfo.IndexOf(
            labels, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);

        void FilterCard(TextBlock section, Border card)
        {
            // Multi-row cards interleave rows with dividers. Only show a divider between two matches.
            IEnumerable<UIElement> rows = card.Child is StackPanel stack ? stack.Children : new[] { card.Child };
            var any = false;
            Border? divider = null;
            foreach (var row in rows)
            {
                if (row is Border line)
                {
                    line.Visibility = Visibility.Collapsed;
                    divider = line;
                    continue;
                }
                var match = Matches($"{section.Text} {Labels(row)}");
                row.Visibility = Show(match);
                if (!match) continue;
                if (any && divider != null) divider.Visibility = Visibility.Visible;
                any = true;
                searchTargets.TryAdd(section.Name, row);
            }
            card.Visibility = Show(any);
        }

        void FilterActions(TextBlock section, UIElement group, Button[] actions, string hint = "")
        {
            var target = actions.FirstOrDefault(action => Matches($"{section.Text} {hint} {Labels(action)}"));
            group.Visibility = Show(target != null);
            if (target != null) searchTargets.TryAdd(section.Name, target);
        }
    }

    // Read localized captions and descriptions only, never editor values or account details.
    private static string Labels(UIElement element) => element switch
    {
        TextBlock { Visibility: Visibility.Visible } label => label.Text,
        Panel panel => string.Join(' ', panel.Children.Select(Labels)),
        Button { Content: string caption } => caption,
        Button { Content: UIElement visual } => Labels(visual),
        _ => ""
    };

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
}

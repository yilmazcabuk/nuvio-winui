using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;

namespace Nuvio.Desktop.Settings;

public sealed partial class SettingsDialog
{
    private readonly Dictionary<string, UIElement> searchTargets = [];
    private double unfilteredOffset;
    private ChoiceButton? unfilteredSection;
    private string? windowsTarget;
    private string? updatesTarget;

    internal string? DeviceTarget => Destination == SettingsDestination.Windows ? windowsTarget : updatesTarget;
    public string SearchPlaceholder => confirming ? "" : ITitleBarSearch.Placeholder(UiStrings.Current[LabelKey.ComposeNavSettings]);
    public string SearchText { get; private set; } = "";
    public event Action? SearchContextChanged;

    public void SubmitSearch()
    {
        if (confirming || string.IsNullOrWhiteSpace(SearchText)) return;
        if (ProfileActions.Visibility == Visibility.Visible)
            ProfileActions.Children.OfType<Button>().First(button => button.Visibility == Visibility.Visible).Focus(FocusState.Keyboard);
        else if (sectionLinks.Length > 0) Jump(sectionLinks[0], focus: true);
        else ClearSearch.Focus(FocusState.Keyboard);
    }

    private void ShowAllSettings(object sender, RoutedEventArgs args)
    {
        Search("");
        SearchContextChanged?.Invoke();
        if (SectionPicker.Visibility == Visibility.Visible) SectionPicker.Focus(FocusState.Keyboard);
        else currentSection?.Focus(FocusState.Keyboard);
    }

    public void Search(string text)
    {
        if (confirming || text == SearchText) return;
        if (string.IsNullOrWhiteSpace(SearchText))
        {
            unfilteredOffset = Preferences.VerticalOffset;
            unfilteredSection = currentSection;
        }
        SearchText = text;
        ApplySearch();
    }

    private void ApplySearch()
    {
        var ui = UiStrings.Current;
        var words = SearchText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var filtering = words.Length != 0;
        searchTargets.Clear();

        // Keep the original editors alive, including unsaved choices and disabled dependencies.
        Session.Visibility = Show(!PreviewingChanges && Matches($"{ui[LabelKey.WindowsProfile]} {Session.Content}"));
        Sync.Visibility = Show(!PreviewingChanges && canSync && Matches($"{ui[LabelKey.WindowsProfile]} {Sync.Content}"));
        ArrangeProfileActions();
        var profile = ProfileActions.Children.Any(action => action.Visibility == Visibility.Visible);
        ProfileActions.Visibility = Show(profile);
        ProfileSummary.Visibility = Show(profile || PreviewingChanges);
        FilterCard(AppearanceSection, AppearanceCard);
        FilterCard(HomeSection, HomeCard);
        FilterActions(ContinueWatchingSection, WatchStyles, [StyleCard, StyleWide, StylePoster]);
        FilterCard(ContinueWatchingSection, WatchCard);
        FilterCard(LibrarySection, LibraryCard);
        FilterCard(SearchSection, SearchCard);
        FilterCard(PlaybackSection, PlaybackCard);
        foreach (var source in SourceActions.Children.OfType<Button>())
        {
            source.Visibility = Show(!PreviewingChanges &&
                Matches($"{SourcesSection.Text} {source.Content} {AutomationProperties.GetHelpText(source)}"));
            if (source.Visibility == Visibility.Visible) searchTargets.TryAdd(SourcesSection.Name, source);
        }
        SourceActions.Visibility = Show(searchTargets.ContainsKey(SourcesSection.Name));
        if (PreviewingChanges)
        {
            TrackingArea.Visibility = FileActions.Visibility = DeviceActions.Visibility = Visibility.Collapsed;
        }
        else
        {
            if (Tracker.Child is FrameworkElement panel)
            {
                var providers = Enum.GetNames<Domain.Tracking.Tracker>().Select(panel.FindName).OfType<Button>().ToArray();
                FilterActions(TrackingSection, TrackingArea, providers, UiStrings.Current[LabelKey.SettingsTrackingServices]);
            }
            FilterActions(ProfilePreferencesSection, FileActions, [ImportButton, ExportButton, ResetButton],
                UiStrings.Current[LabelKey.SettingsFilesHint]);
            // Index the destination's labels, never a profile name, identifier or diagnostic message.
            windowsTarget = FilterDevice(WindowsOptions, "Windows",
                ("Tray", LabelKey.WindowsCloseToTray, $"tray {ui[LabelKey.WindowsTrayHint]}"),
                ("ReduceMotion", LabelKey.SettingsAppearanceReduceMotion, "reduce motion"),
                ("IconChoice", LabelKey.WindowsAppIcon, ui[LabelKey.WindowsIconHint]),
                ("Shortcuts", LabelKey.WindowsUpdateShortcuts, ""),
                ("Discord", LabelKey.WindowsDiscordSharing, ui[LabelKey.WindowsProfile]),
                ("ApplicationId", LabelKey.WindowsDiscordId, ""),
                ("ClearReport", LabelKey.WindowsClearReport, ui[LabelKey.WindowsLastError]));
            updatesTarget = FilterDevice(UpdateOptions, ui[LabelKey.ComposeSettingsRootCheckUpdatesTitle],
                ("Channel", LabelKey.UpdatesChannelTitle,
                    $"{ui[LabelKey.UpdatesChannelStable]} {ui[LabelKey.UpdatesChannelBeta]} {ui[LabelKey.UpdatesChannelAllReleases]}"),
                ("Automatic", LabelKey.WindowsCheckUpdatesAtLaunch, ""),
                ("CheckButton", LabelKey.UpdatesTitleStatus, ""));
            DeviceActions.Visibility = Show(searchTargets.ContainsKey(DeviceSection.Name));
        }

        foreach (var link in Links.Children.OfType<ChoiceButton>())
        {
            var header = (TextBlock)FindName((string)link.Tag);
            link.Visibility = header.Visibility = Show(searchTargets.ContainsKey(header.Name));
        }
        RefreshSections();
        NoResults.Text = ITitleBarSearch.NoResults;
        var empty = filtering && !profile && sectionLinks.Length == 0;
        var announce = empty && NoResults.Visibility != Visibility.Visible;
        NoResults.Visibility = ClearSearch.Visibility = Show(empty);
        if (announce) FormFeedback.Announce(NoResults);
        if (!filtering)
        {
            searchTargets.Clear();
            Preferences.UpdateLayout();
            if (unfilteredSection != null && sectionLinks.Contains(unfilteredSection)) MarkSection(unfilteredSection);
        }
        Preferences.ChangeView(null, filtering ? 0 : unfilteredOffset, null, true);

        bool Matches(string labels) => words.All(word => CultureInfo.CurrentUICulture.CompareInfo.IndexOf(
            labels, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);

        string? FilterDevice(Button link, string title, params (string Name, LabelKey Label, string Aliases)[] controls)
        {
            var prefix = $"{DeviceSection.Text} {title}";
            var group = Matches(prefix);
            var target = group ? default : controls.FirstOrDefault(control => Matches($"{prefix} {ui[control.Label]}"));
            if (!group && target.Name == null)
                target = controls.FirstOrDefault(control => Matches($"{prefix} {ui[control.Label]} {control.Aliases}"));
            link.Content = target.Name == null ? title : $"{title} · {ui[target.Label]}";
            link.Visibility = Show(group || target.Name != null);
            if (link.Visibility == Visibility.Visible) searchTargets.TryAdd(DeviceSection.Name, link);
            return target.Name;
        }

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

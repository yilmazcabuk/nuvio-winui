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

    public string SearchPlaceholder => confirming ? "" : ITitleBarSearch.Placeholder(UiStrings.Current[LabelKey.ComposeNavSettings]);
    public string SearchText { get; private set; } = "";
    public event Action? SearchContextChanged;

    public void SubmitSearch()
    {
        if (confirming || string.IsNullOrWhiteSpace(SearchText)) return;
        if (currentSection != null) Jump(currentSection, focus: true);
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
        var clear = string.IsNullOrWhiteSpace(text);
        ApplySearch(clear ? unfilteredSection : null);
        if (clear && currentSection == unfilteredSection)
            Preferences.ChangeView(null, unfilteredOffset, null, true);
    }

    private void ApplySearch(ChoiceButton? preferred = null)
    {
        var ui = UiStrings.Current;
        var words = SearchText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var filtering = words.Length != 0;
        searchTargets.Clear();

        // All six pages stay mounted so filtering and navigation preserve the same draft.
        FilterChoices(AppearanceSection, NavigationLabel, NavigationPicker);
        FilterCard(AppearanceSection, AppearanceCard);
        ShowThemes(themesExpanded || (filtering && ThemeRow.Visibility == Visibility.Visible));
        FilterChoices(AppearanceSection, DetailsLabel, DetailsLayouts, DetailsHint.Text);
        DetailsHint.Visibility = DetailsLayouts.Visibility;
        FilterChoices(HomeSection, LayoutLabel, HomeLayouts);
        FilterCard(HomeSection, HomeCard);
        FilterActions(HomeSection, WatchStyles, [StyleCard, StyleWide, StylePoster], ContinueWatchingSection.Text);
        FilterCard(HomeSection, WatchCard, ContinueWatchingSection.Text);
        ContinueWatchingSection.Visibility = Show(WatchStyles.Visibility == Visibility.Visible || WatchCard.Visibility == Visibility.Visible);
        FilterCard(PlaybackSection, PlaybackCard);
        LanguageHint.Visibility = LanguageChoicesGrid.Visibility;

        FilterPanel(AppearanceSection, presetPanel, "interface presets cinema minimal information rich TV desktop OLED");
        FilterPanel(AppearanceSection, themeEditor, "custom accent color colour theme editor background gradient acrylic mica solid Windows dynamic artwork scale interface corners radius border cards surfaces transparency navigation player controls menu opacity");
        FilterPanel(AppearanceSection, posterPanel, "library posters size style width hover effect progress indicator shape badges ratings resolution watched episodes");
        FilterPanel(HomeSection, HomePanel, "edit home rows catalogues genres collections downloads unwatched banner height source logo metadata ratings year runtime synopsis trailer previews delay navigation icons text tabs sidebar startup last tab calendar party keyboard shortcuts");
        FilterPanel(PlaybackSection, player, "player controls layout timing auto hide seek jumps intervals hold speed shortcuts keyboard timeline thickness thumbnail chapters intro skip next episode countdown caption subtitle presets");
        var showSources = !PreviewingChanges && FilterRows(ConnectionsSection, SourceActions.Children, SourcesSection.Text);
        SourceGroup.Visibility = SourceActions.Visibility = Show(showSources);
        var service = !PreviewingChanges && Tracker.Child is Tracking.TrackingPanel panel
            ? panel.FilterServices(labels => Matches($"{ConnectionsSection.Text} {TrackingSection.Text} {ui[LabelKey.SettingsTrackingServices]} {labels}"))
            : null;
        TrackingArea.Visibility = Show(service != null);
        if (service != null) searchTargets.TryAdd(ConnectionsSection.Name, service);

        var account = $"{ProfileSection.Text} {ui[LabelKey.WindowsProfile]} {ProfileStatus.Text}";
        Session.Visibility = Show(!PreviewingChanges && Matches($"{account} {Session.Content}"));
        Sync.Visibility = Show(!PreviewingChanges && canSync && Matches($"{account} {Sync.Content}"));
        var profileAction = ProfileActions.Children.OfType<Button>().FirstOrDefault(button => button.Visibility == Visibility.Visible);
        ProfileSummary.Visibility = Show(profileAction != null);
        if (profileAction != null) searchTargets.TryAdd(ProfileSection.Name, profileAction);
        FilterCard(ProfileSection, PrivacyCard, $"{PrivacySection.Text} {ui[LabelKey.ComposeNavSearch]} {ui[LabelKey.SettingsContentDiscoveryRecentSearches]}");
        PrivacySection.Visibility = PrivacyCard.Visibility;

        IconPanel.Visibility = Visibility.Collapsed;
        if (PreviewingChanges)
        {
            FileActions.Visibility = DeviceActions.Visibility = Visibility.Collapsed;
        }
        else
        {
            FilterActions(ProfileSection, TransferRow, [ImportButton, ExportButton],
                $"{ProfilePreferencesSection.Text} {ui[LabelKey.SettingsTransferJson]} {ui[LabelKey.SettingsFilesHint]}");
            FilterActions(ProfileSection, ResetButton, [ResetButton],
                $"{ProfilePreferencesSection.Text} {ui[LabelKey.SettingsResetHint]}");
            TransferDivider.Visibility = Show(TransferRow.Visibility == Visibility.Visible && ResetButton.Visibility == Visibility.Visible);
            FileActions.Visibility = Show(TransferRow.Visibility == Visibility.Visible || ResetButton.Visibility == Visibility.Visible);
            if (device != null)
            {
                var iconPrefix = $"{DeviceSection.Text} Windows {IconLabel.Text} {ui[LabelKey.WindowsTaskbarPreview]}";
                var icon = IconCards.Children.OfType<ChoiceButton>().FirstOrDefault(card => Matches($"{iconPrefix} {card.Label}"));
                var shortcut = Matches($"{DeviceSection.Text} {ui[LabelKey.WindowsShortcuts]} {Shortcuts.Content} {IconHint.Text} {ui[LabelKey.WindowsIconHint]}");
                IconPanel.Visibility = Show(icon != null || shortcut);
                if (icon != null || shortcut) searchTargets.TryAdd(DeviceSection.Name, icon ?? (Button)Shortcuts);
            }
            // Index the destination's labels, never a profile name, identifier or diagnostic message.
            var windowsTarget = FilterDevice(WindowsOptions, device != null, "Windows", "\uE8A1", LabelKey.WindowsOptionsHint,
                ("Tray", LabelKey.WindowsCloseToTray, $"tray {ui[LabelKey.WindowsTrayHint]}"),
                ("ReduceMotion", LabelKey.SettingsAppearanceReduceMotion, "reduce motion"),
                ("Discord", LabelKey.WindowsDiscordSharing, ui[LabelKey.WindowsProfile]),
                ("ApplicationId", LabelKey.WindowsDiscordId, ""),
                ("ClearReport", LabelKey.WindowsClearReport, ui[LabelKey.WindowsLastError]));
            var updatesTarget = FilterDevice(UpdateOptions, updates != null, ui[LabelKey.WindowsUpdates], "\uE896", LabelKey.WindowsUpdatesHint,
                ("Channel", LabelKey.UpdatesChannelTitle,
                    $"{ui[LabelKey.UpdatesChannelStable]} {ui[LabelKey.UpdatesChannelBeta]} {ui[LabelKey.UpdatesChannelAllReleases]}"),
                ("Automatic", LabelKey.WindowsCheckUpdatesAtLaunch, ""),
                ("CheckButton", LabelKey.ComposeSettingsRootCheckUpdatesTitle, ui[LabelKey.UpdatesTitleStatus]));
            ExpandDevice(!filtering ? expandedDevice : windowsTarget != null ? WindowsOptions : updatesTarget != null ? UpdateOptions : null);
            DeviceDivider.Visibility = Show(WindowsOptions.Visibility == Visibility.Visible && UpdateOptions.Visibility == Visibility.Visible);
            DeviceActions.Visibility = Show(WindowsOptions.Visibility == Visibility.Visible || UpdateOptions.Visibility == Visibility.Visible);
        }

        foreach (var page in pages)
            page.Link.Visibility = Show(searchTargets.ContainsKey(page.Heading.Name));
        ArrangeGroups();
        // The exact Windows group takes priority over the optional Windows accent.
        if (preferred == null && SearchText.Trim().Equals("Windows", StringComparison.OrdinalIgnoreCase))
            preferred = pages.First(page => page.Body == DevicePage).Link;
        RefreshSections(preferred);
        NoResults.Text = ITitleBarSearch.NoResults;
        var empty = filtering && sectionLinks.Length == 0;
        var announce = empty && NoResults.Visibility != Visibility.Visible;
        NoResults.Visibility = ClearSearch.Visibility = Show(empty);
        if (announce) FormFeedback.Announce(NoResults);
        if (!filtering) searchTargets.Clear();
        Preferences.UpdateLayout();
        Preferences.ChangeView(null, 0, null, true);

        bool Matches(string labels) => words.All(word => CultureInfo.CurrentUICulture.CompareInfo.IndexOf(
            labels, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);

        Control? FilterDevice(DisclosureButton link, bool available, string title, string glyph, LabelKey hint,
            params (string Name, LabelKey Label, string Aliases)[] controls)
        {
            var prefix = $"{DeviceSection.Text} {title}";
            var group = Matches(prefix);
            var target = group ? default : controls.FirstOrDefault(control => Matches($"{prefix} {ui[control.Label]}"));
            if (!group && target.Name == null)
                target = controls.FirstOrDefault(control => Matches($"{prefix} {ui[control.Label]} {control.Aliases}"));
            link.Visibility = Show(available && (group || target.Name != null || Matches($"{prefix} {ui[hint]}")));
            if (link.Visibility != Visibility.Visible) return null;
            link.Content ??= new SectionEntry(title, glyph, ui[hint]);
            AutomationProperties.SetName(link, title);
            AutomationProperties.SetHelpText(link, ui[hint]);
            Control? match = target.Name switch
            {
                null => null,
                "Tray" when !Tray.IsEnabled => WindowsOptions,
                "ApplicationId" when !Discord.IsOn => Discord,
                "ClearReport" when LastFailure.Visibility != Visibility.Visible => WindowsOptions,
                _ => (link == WindowsOptions ? FindName(target.Name) : updates?.FindName(target.Name)) as Control
            };
            searchTargets.TryAdd(DeviceSection.Name, match ?? link);
            return match;
        }

        void FilterPanel(TextBlock section, FrameworkElement panel, string keywords)
        {
            panel.Visibility = Show(Matches($"{section.Text} {keywords}"));
            if (panel.Visibility == Visibility.Visible) searchTargets.TryAdd(section.Name, panel);
        }

        void FilterChoices(TextBlock section, TextBlock title, Grid choices, string hint = "")
        {
            FilterActions(section, choices, choices.Children.OfType<Button>().ToArray(), $"{title.Text} {hint}");
            title.Visibility = choices.Visibility;
        }

        void FilterCard(TextBlock page, Border card, string group = "")
        {
            IEnumerable<UIElement> rows = card.Child is StackPanel panel ? panel.Children : new[] { card.Child };
            card.Visibility = Show(FilterRows(page, rows, group));
        }

        bool FilterRows(TextBlock page, IEnumerable<UIElement> rows, string group)
        {
            // Multi-row cards interleave controls with dividers. Only divide visible matches.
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
                if (row == ThemeRow)
                {
                    var prefix = $"{page.Text} {ThemeLabel.Text} {ui[LabelKey.SettingsAppearanceSectionTheme]}";
                    var theme = ThemeCards.Children.OfType<ChoiceButton>().FirstOrDefault(card => Matches($"{prefix} {card.Label}"));
                    row.Visibility = Show(theme != null);
                    if (theme != null) searchTargets.TryAdd(page.Name, Matches(prefix) ? ThemePicker : theme);
                }
                else if (row == LanguageChoicesGrid)
                {
                    row.Visibility = Show(FilterRows(page, LanguageChoicesGrid.Children, LanguageHint.Text));
                }
                else
                {
                    row.Visibility = Show(Matches($"{page.Text} {group} {Labels(row)}"));
                    if (row.Visibility == Visibility.Visible) searchTargets.TryAdd(page.Name, row);
                }
                if (row.Visibility != Visibility.Visible) continue;
                if (any && divider != null) divider.Visibility = Visibility.Visible;
                any = true;
            }
            return any;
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
        Button { Content: SectionEntry entry } button => $"{entry.Label} {AutomationProperties.GetHelpText(button)}",
        Button { Content: string caption } => caption,
        Button { Content: UIElement visual } => Labels(visual),
        _ => ""
    };

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
}

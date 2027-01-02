using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Settings;

public sealed partial class SettingsDialog
{
    internal HomeCustomizationPanel HomePanel { get; } = new();
    private readonly AppearancePanel appearance = new();
    private readonly LibraryCustomizationPanel library = new();
    private readonly PlayerCustomizationPanel player = new();
    private readonly TextBox presetName = new() { MaxLength = 40, PlaceholderText = "Name this preset", MinWidth = 0 };
    private readonly Button savePreset = new() { Content = "Keep preset", Style = DesignMetrics.Style("DialogAction") };
    private readonly StackPanel savedPresets = new() { Spacing = 6 };
    private readonly Grid presetButtons = new() { ColumnSpacing = 8, RowSpacing = 8 };
    private readonly StackPanel presetPanel = new() { Spacing = 10 };
    private readonly LivePreview livePreview = new();
    private readonly StackPanel posterPanel = new() { Spacing = 10 };
    private readonly StackPanel themeEditor = new() { Spacing = 10 };
    private bool populating;

    private void BuildCustomization()
    {
        presetPanel.Children.Add(Heading("Interface presets"));
        presetPanel.Children.Add(presetButtons);
        foreach (var style in Enum.GetValues<InterfaceStyle>())
        {
            var label = style switch { InterfaceStyle.InformationRich => "Information rich", InterfaceStyle.TV => "TV mode", _ => style.ToString() };
            var button = new ChoiceButton
            {
                Tag = style,
                Style = DesignMetrics.Style("DialogAction"), Content = label, HorizontalAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetAutomationId(button, $"Preset{style}");
            button.Click += (_, _) => Populate(InterfacePreset.Apply(style, Draft()));
            presetButtons.Children.Add(button);
        }
        presetPanel.SizeChanged += (_, args) =>
            ArrangeGrid(presetButtons, (args.NewSize.Width / DesktopMotion.SystemSettings.TextScaleFactor) switch
            {
                >= 480 => 3, >= 318 => 2, _ => 1
            });
        var edit = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(), new() { Width = GridLength.Auto } } };
        AutomationProperties.SetName(presetName, "Preset name");
        presetName.TextChanging += (_, _) => UpdatePresetAction();
        savePreset.Click += (_, _) =>
        {
            var draft = Draft();
            var preset = InterfacePreset.Capture(presetName.Text, draft);
            if (!preset.IsValid()) return;
            draftBase = draftBase with { Presets = draft.Presets.Save(preset) };
            presetName.Text = "";
            RefreshPresets();
        };
        edit.Children.Add(presetName);
        Grid.SetColumn(savePreset, 1);
        edit.Children.Add(savePreset);
        var custom = new StackPanel { Spacing = 10, Children = { savedPresets, edit, new TextBlock
        {
            Text = "Keep up to 10 presets. Save changes to this profile, then share them with Profile → Export.",
            Style = DesignMetrics.Style("CaptionText"), TextWrapping = TextWrapping.Wrap
        } } };
        presetPanel.Children.Add(new Expander
        {
            Content = custom, Header = "My presets", HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, IsExpanded = opened.Presets.Items.Count > 0
        });
        AppearancePage.Children.Insert(1, presetPanel);
        themeEditor.Children.Add(Heading("Colours, materials and scale"));
        themeEditor.Children.Add(appearance);
        AppearancePage.Children.Insert(AppearancePage.Children.IndexOf(DetailsLabel), themeEditor);
        posterPanel.Children.Add(Heading("Library and posters"));
        posterPanel.Children.Add(library);
        AppearancePage.Children.Add(posterPanel);
        HomePage.Children.Insert(HomePage.Children.IndexOf(ContinueWatchingSection), HomePanel);
        PlaybackPage.Children.Add(player);
        appearance.Changed += RefreshPreview;
        HomePanel.Changed += RefreshPreview;
        library.Changed += RefreshPreview;
        player.Changed += RefreshPreview;
        themes.Changed += _ => RefreshPreview();
        navigation.Changed += _ => RefreshPreview();
        homeLayouts.Changed += _ => RefreshPreview();
        detailsLayouts.Changed += _ => RefreshPreview(details: true);
        PureBlack.Toggled += (_, _) => RefreshPreview();
        Rotate.Toggled += (_, _) => RefreshPreview();
        ContinueWatching.Toggled += (_, _) => RefreshPreview();

        static TextBlock Heading(string label) => new() { Text = label, Style = DesignMetrics.Style("GroupHeading") };
    }

    private void RefreshPresets()
    {
        savedPresets.Children.Clear();
        foreach (var preset in draftBase.Presets.Items)
        {
            var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(), new() { Width = GridLength.Auto } } };
            var apply = new Button
            {
                Content = preset.Name, Style = DesignMetrics.Style("DialogAction"),
                HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 0
            };
            AutomationProperties.SetName(apply, $"Apply {preset.Name}");
            apply.Click += (_, _) => Populate(preset.Apply(Draft()));
            var remove = new Button { Content = "Remove", Style = DesignMetrics.Style("DialogAction") };
            AutomationProperties.SetName(remove, $"Remove {preset.Name}");
            remove.Click += (_, _) =>
            {
                draftBase = draftBase with { Presets = draftBase.Presets.Remove(preset.Name) };
                RefreshPresets();
                presetName.Focus(FocusState.Programmatic);
            };
            row.Children.Add(apply);
            Grid.SetColumn(remove, 1);
            row.Children.Add(remove);
            savedPresets.Children.Add(row);
        }
        UpdatePresetAction();
        UpdateDraftStatus();
    }

    private void UpdatePresetAction()
    {
        var name = presetName.Text.Trim();
        var update = draftBase.Presets.Items.Any(preset => preset.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        savePreset.Content = update ? "Replace" : "Keep preset";
        savePreset.IsEnabled = name.Length > 0 && !name.Any(char.IsControl) &&
            (update || draftBase.Presets.Items.Count < PresetBook.Capacity);
    }

    private void ArrangePreview()
    {
        var wide = Sidebar.Visibility == Visibility.Visible;
        var host = wide ? WidePreview : SmallPreview;
        if (host.Child != livePreview)
        {
            WidePreview.Child = SmallPreview.Child = null;
            host.Child = livePreview;
        }
        var showing = !confirming && (AppearancePage.Visibility == Visibility.Visible ||
            HomePage.Visibility == Visibility.Visible || PlaybackPage.Visibility == Visibility.Visible);
        WidePreview.Visibility = Show(showing && wide && Pane.MaxHeight >= 372);
        SmallPreview.Visibility = Show(showing && !wide && Pane.MaxHeight >= 335);
        livePreview.Compact = !wide;
    }

    private void RefreshPreview() => RefreshPreview(false);

    private void RefreshPreview(bool details)
    {
        if (populating) return;
        if (details) livePreview.ShowDetails();
        var current = Draft();
        livePreview.Update(current);
        foreach (var button in presetButtons.Children.OfType<ChoiceButton>())
        {
            var matches = InterfacePreset.Apply((InterfaceStyle)button.Tag, current) == current;
            button.SetSelection(matches, (string)button.Content);
            button.Style = DesignMetrics.Style(matches ? "DialogPrimaryAction" : "DialogAction");
        }
        UpdateDraftStatus();
    }
}

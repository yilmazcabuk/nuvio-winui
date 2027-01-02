using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Nuvio.Application.Localization;
using Nuvio.Domain.Settings;
using Nuvio.Windows.Integration;
using global::Windows.Graphics.Imaging;

namespace Nuvio.Desktop.Settings;

public sealed partial class SettingsDialog
{
    private readonly PreviewGroup<DesktopNavigationLayout> navigation = new();
    private readonly PreviewGroup<ProfileTheme> themes = new();
    private readonly PreviewGroup<HomeLayout> homeLayouts = new();
    private readonly PreviewGroup<DetailsLayout> detailsLayouts = new();
    private readonly PreviewGroup<WindowIcon> icons = new();
    private readonly Dictionary<WindowIcon, Image> iconImages = [];
    private bool themesExpanded;

    private sealed class PreviewGroup<T> where T : struct, Enum
    {
        private readonly Dictionary<T, (ChoiceButton Button, Border Check, string Label)> options = [];
        internal T Value { get; private set; }
        internal ChoiceButton Current => options[Value].Button;
        internal Action<T>? Changed { get; set; }

        internal void Add(T value, ChoiceButton button, Border check, string label)
        {
            options.Add(value, (button, check, label));
            button.Click += (_, _) => Select(value);
        }

        internal void Select(T selected)
        {
            Value = selected;
            foreach (var (value, option) in options)
                MarkChoice(option.Button, option.Check, option.Label, value.Equals(selected));
            Changed?.Invoke(selected);
        }
    }

    private static void MarkChoice(ChoiceButton button, Border check, string label, bool active)
    {
        var resources = App.Current.Resources;
        if (active)
        {
            button.BorderBrush = (Brush)resources["Selection"];
            button.Background = (Brush)resources["SelectionTint"];
        }
        else
        {
            button.ClearValue(Control.BorderBrushProperty);
            button.ClearValue(Control.BackgroundProperty);
        }
        var reveal = active && !button.Selected && button.IsLoaded;
        check.Visibility = Show(active);
        button.SetSelection(active, label);
        if (reveal) DesktopMotion.Reveal(check);
    }

    private void AddCard<T>(PreviewGroup<T> group, Grid host, T value, string label, FrameworkElement illustration,
        int height, LabelKey? hint = null) where T : struct, Enum
    {
        var check = new Border
        {
            Style = (Style)Resources["WatchStyleCheck"],
            Child = new FontIcon { Glyph = "\uE73E", FontSize = 11, Foreground = (Brush)App.Current.Resources["SelectionForeground"] }
        };
        var content = new StackPanel
        {
            Spacing = 5, Margin = new Thickness(0, hint.HasValue ? 20 : 12, 0, 2),
            Children =
            {
                new Viewbox { MaxHeight = height, Child = illustration, Stretch = Stretch.Uniform },
                new TextBlock { Text = label, Style = (Style)Resources["StyleName"] }
            }
        };
        var button = new ChoiceButton
        {
            Name = host.Name + value,
            Style = (Style)Resources["WatchStyleOption"],
            VerticalAlignment = VerticalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Top,
            Content = new Grid { Children = { content, check } }
        };
        if (hint.HasValue)
        {
            var caption = UiStrings.Current[hint.Value];
            content.Children.Add(new TextBlock { Text = caption, Style = (Style)Resources["StyleHint"] });
            AutomationProperties.SetHelpText(button, caption);
        }
        AutomationProperties.SetAutomationId(button, button.Name);
        group.Add(value, button, check, label);
        host.Children.Add(button);
    }

    private void BuildPreviews()
    {
        var ui = UiStrings.Current;
        foreach (var (layout, label) in NavigationChoices)
            AddCard(navigation, NavigationPicker, layout, label, SettingsIllustration.Navigation(layout), 132,
                layout == DesktopNavigationLayout.TopBar ? LabelKey.SettingsNavTopHint : LabelKey.SettingsNavSideHint);

        AddCard(homeLayouts, HomeLayouts, HomeLayout.Cinematic, ui[LabelKey.SettingsCinematic],
            SettingsIllustration.Home(HomeLayout.Cinematic), 122, LabelKey.SettingsHomeCinematicHint);
        AddCard(homeLayouts, HomeLayouts, HomeLayout.Balanced, ui[LabelKey.SettingsBalanced],
            SettingsIllustration.Home(HomeLayout.Balanced), 122, LabelKey.SettingsHomeBalancedHint);
        AddCard(homeLayouts, HomeLayouts, HomeLayout.Compact, ui[LabelKey.SettingsCompact],
            SettingsIllustration.Home(HomeLayout.Compact), 122, LabelKey.SettingsHomeCompactHint);

        AddCard(detailsLayouts, DetailsLayouts, DetailsLayout.Cinematic, ui[LabelKey.SettingsCinematic],
            SettingsIllustration.Details(DetailsLayout.Cinematic), 164, LabelKey.SettingsDetailsCinematicHint);
        AddCard(detailsLayouts, DetailsLayouts, DetailsLayout.Compact, ui[LabelKey.SettingsCompact],
            SettingsIllustration.Details(DetailsLayout.Compact), 164, LabelKey.SettingsDetailsCompactHint);

        ProfileTheme[] palette =
        [
            ProfileTheme.White, ProfileTheme.Graphite, ProfileTheme.Violet, ProfileTheme.ArcticBlue,
            ProfileTheme.Ocean, ProfileTheme.Jade, ProfileTheme.Emerald, ProfileTheme.Amber,
            ProfileTheme.Gold, ProfileTheme.RoseGold, ProfileTheme.Rose, ProfileTheme.Crimson
        ];
        foreach (var theme in palette)
            AddCard(themes, ThemeCards, theme, new ThemeChoice(theme).Label, SettingsIllustration.Theme(theme), 61);

        themes.Changed = RefreshTheme;
        if (device == null) return;
        icons.Changed = icon =>
        {
            PreviewIcon(iconImages[icon].Source);
            DeviceIconName.Text = PendingIconName.Text = icons.Current.Label;
            IconHint.Text = ui.Format(LabelKey.WindowsShortcutHint, icons.Current.Label);
            AutomationProperties.SetName(TaskbarPreview, $"{ui[LabelKey.WindowsTaskbarPreview]} · {icons.Current.Label}");
            ShortcutStatus.Visibility = Visibility.Collapsed;
            UpdateDraftStatus();
        };
        foreach (var icon in Enum.GetValues<WindowIcon>())
        {
            var label = ui[icon switch
            {
                WindowIcon.ArcticBlue => LabelKey.WindowsAppIconArcticBlue,
                WindowIcon.Copper => LabelKey.WindowsAppIconCopper,
                WindowIcon.Emerald => LabelKey.WindowsAppIconEmerald,
                WindowIcon.Gold => LabelKey.WindowsAppIconGold,
                WindowIcon.Graphite => LabelKey.WindowsAppIconGraphite,
                WindowIcon.RoseGold => LabelKey.WindowsAppIconRoseGold,
                _ => LabelKey.WindowsAppIconOriginal
            }];
            var picture = new Image { Width = 38, Height = 38, FlowDirection = FlowDirection.LeftToRight };
            iconImages.Add(icon, picture);
            picture.Loaded += LoadIcon;
            AddIconOption(icon, label, picture);

            async void LoadIcon(object sender, RoutedEventArgs args)
            {
                picture.Loaded -= LoadIcon;
                picture.Source = await IconSourceAsync(icon);
                if (icons.Value == icon) PreviewIcon(picture.Source);
            }
        }
        icons.Select(device.Current.Icon);
        SetIconLabel(Shortcuts, LabelKey.WindowsUpdateShortcuts, "\uE895");
        Shortcuts.IsEnabled = device.UpdateShortcuts != null;
        ToolTipService.SetToolTip(Shortcuts, ui[LabelKey.WindowsIconHint]);
        AutomationProperties.SetHelpText(Shortcuts, ui[LabelKey.WindowsIconHint]);
    }

    private void PreviewIcon(ImageSource? source) =>
        DeviceIcon.Source = TaskbarIcon.Source = PendingIcon.Source = source;

    private void AddIconOption(WindowIcon icon, string label, Image picture)
    {
        var check = new Border
        {
            Style = (Style)Resources["WatchStyleCheck"], Width = 15, Height = 15,
            Child = new FontIcon { Glyph = "\uE73E", FontSize = 10, IsTextScaleFactorEnabled = false,
                Foreground = (Brush)App.Current.Resources["SelectionForeground"] }
        };
        var content = new StackPanel
        {
            Spacing = 5,
            Children = { picture, new TextBlock { Text = label, Style = (Style)Resources["StyleName"], FontSize = 12 } }
        };
        var button = new ChoiceButton
        {
            Name = IconCards.Name + icon, Style = (Style)Resources["IconOption"],
            VerticalAlignment = VerticalAlignment.Stretch,
            Content = new Grid { Children = { content, check } }
        };
        AutomationProperties.SetAutomationId(button, button.Name);
        icons.Add(icon, button, check, label);
        IconCards.Children.Add(button);
    }

    private static async Task<ImageSource> IconSourceAsync(WindowIcon icon)
    {
        // A URI-backed Image displays the first (16px) frame. Use the largest
        // embedded frame for both previews, including on high-DPI screens.
        var preferences = new WindowsPreferences(Icon: icon);
        try
        {
            using var input = preferences.OpenIcon(AppContext.BaseDirectory).AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(input);
            var frame = await decoder.GetFrameAsync(decoder.FrameCount - 1);
            // WinUI can upload the icon again after the panel is hidden. The XAML bitmap
            // needs to own the pixels for every upload, even after the decoder stream closes.
            var data = await frame.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            var source = new WriteableBitmap((int)frame.PixelWidth, (int)frame.PixelHeight);
            using var buffer = source.PixelBuffer.AsStream();
            buffer.Write(data.DetachPixelData());
            source.Invalidate();
            return source;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return new BitmapImage(new Uri(preferences.IconPath(AppContext.BaseDirectory)));
        }
    }

    private void RefreshTheme(ProfileTheme theme)
    {
        ThemeSwatch.Background = new ThemeChoice(theme).Swatch;
        CurrentTheme.Text = themes.Current.Label;
        AutomationProperties.SetName(ThemePicker, $"{ThemeLabel.Text} · {CurrentTheme.Text}");
    }

    private void ToggleThemes(object sender, RoutedEventArgs args)
    {
        themesExpanded = ThemeCards.Visibility != Visibility.Visible;
        ShowThemes(themesExpanded);
        if (themesExpanded)
        {
            ThemeRow.UpdateLayout();
            ThemeRow.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
        }
    }

    private void ShowThemes(bool visible)
    {
        ThemeCards.Visibility = Show(visible);
        ThemeArrow.Glyph = visible ? "\uE70E" : "\uE70D";
    }

    private void ArrangePreviews(double width)
    {
        // Match Continue Watching at snapped widths. If text scaling leaves
        // less than a button's worth of room per label, stack the group.
        var labelWidth = width / DesktopMotion.SystemSettings.TextScaleFactor;
        var columns = labelWidth >= 300 ? 2 : 1;
        ArrangeGrid(NavigationPicker, columns);
        ArrangeGrid(DetailsLayouts, columns);
        ArrangeGrid(HomeLayouts, labelWidth >= 332 ? 3 : 1);
        ArrangeGrid(ThemeCards, width >= 600 ? 4 : width >= 420 ? 3 : 2);
        var narrow = width < 510;
        Grid.SetRow(ThemeCards, narrow ? 2 : 1);
        Grid.SetRow(ThemePicker, narrow ? 1 : 0);
        Grid.SetColumn(ThemePicker, narrow ? 0 : 1);
        Grid.SetColumnSpan(ThemePicker, narrow ? 2 : 1);
        ThemePicker.MinWidth = narrow ? 0 : 180;
        ThemePicker.Margin = new Thickness(0, narrow ? 6 : 0, 0, 0);
    }

    private void ConfirmShortcuts(object sender, RoutedEventArgs args)
    {
        if (saving || transferring || confirming || PreviewingChanges || device?.UpdateShortcuts == null) return;
        ShowConfirmation(Shortcuts, shortcuts: true);
    }

    private void CancelShortcuts(object sender, RoutedEventArgs args) => RestoreEditor();

    private void UpdateShortcuts()
    {
        if (device?.UpdateShortcuts is not { } update) return;
        var results = update(icons.Value);
        var count = results.Count(status => status == ShortcutResult.Updated);
        var ui = UiStrings.Current;
        ShortcutStatus.Text = count switch
        {
            _ when results.Contains(ShortcutResult.Denied) => ui.Format(LabelKey.WindowsShortcutsDenied, count),
            _ when results.Contains(ShortcutResult.Failed) => ui.Format(LabelKey.WindowsShortcutsFailed, count),
            0 => ui[LabelKey.WindowsShortcutsEmpty],
            1 => ui[LabelKey.WindowsShortcutUpdated],
            _ => ui.Format(LabelKey.WindowsShortcutsUpdated, count)
        };
        ShortcutStatus.Visibility = Visibility.Visible;
        FormFeedback.Announce(ShortcutStatus);
    }
}

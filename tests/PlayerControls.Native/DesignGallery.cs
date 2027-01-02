using Microsoft.UI.Xaml;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Settings;
using Windows.UI.ViewManagement;

namespace Nuvio.Desktop;

/// <summary>Isolated WinUI specimen built only by Controls.targets. No accounts, network or settings store.</summary>
public sealed partial class DesignGallery : UserControl
{
    private readonly List<(SolidColorBrush Brush, TextBlock Value)> swatches = [];
    private readonly ProfileTheme[] themes = Enum.GetValues<ProfileTheme>();
    private bool playing;

    public DesignGallery()
    {
        InitializeComponent();
        ChooseScene(FeaturedTab, new());
        SceneGlow.UseDusk();
        foreach (var key in new[] { "Surface", "ElevatedSurface", "PosterSurface", "Accent", "PrimaryText",
            "SecondaryText", "MutedText", "ErrorText" })
            AddColor(key);
        AddType("DialogHeading", "Dialog heading", "Bold");
        AddType("SectionHeading", "Section heading", "Semibold");
        AddType("ItemTitle", "Item title", "Semibold");
        AddType("FieldLabel", "Field label", "Semibold");
        AddType("BodyText", "Body text", "Regular");
        AddType("CaptionText", "Supporting caption", "Regular");
        Palette.ItemsSource = themes.Select(theme => new ThemeChoice(theme)).ToArray();
        Palette.SelectedIndex = 0;
        Editor.TextChanging += (_, _) => Save.IsEnabled = !string.IsNullOrWhiteSpace(Editor.Text);
        SizeChanged += (_, args) => ArrangeGallery(args.NewSize.Width);
    }

    internal static DesignGallery Show(Window window)
    {
        var gallery = new DesignGallery { MaxWidth = 1120 };
        window.Title = "Nuvio design system";
        window.Content = new ScrollViewer
        {
            Content = gallery,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Background = gallery.Background
        };
        gallery.Loaded += (_, _) =>
        {
            var scale = gallery.XamlRoot.RasterizationScale;
            var work = DisplayArea.GetFromWindowId(window.AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            window.AppWindow.ResizeClient(new(Math.Min((int)(gallery.MaxWidth * scale), work.Width - 64),
                Math.Min((int)Math.Ceiling(800 * scale), work.Height - 96)));
        };
        window.Activate();
        return gallery;
    }

    private void ArrangeGallery(double width)
    {
        var compact = width < 740;
        Page.Padding = compact ? new(16, 20, 16, 20) : new(32, 24, 32, 24);
        Grid.SetColumnSpan(Heading, compact ? 2 : 1);
        Grid.SetRow(Appearance, compact ? 1 : 0);
        Grid.SetColumn(Appearance, compact ? 0 : 1);
        Grid.SetColumnSpan(Appearance, compact ? 2 : 1);
        Appearance.Margin = new(0, compact ? 16 : 0, 0, 0);
        Scene.Background = (Brush)App.Current.Resources[compact ? "WelcomeCompactShade" : "WelcomeShade"];
        Scene.Padding = new(0, 0, 0, compact ? 110 : 0);
        Feature.FontSize = compact ? DesignMetrics.Size("CatalogHeadingSize") : DesignMetrics.MediaHeadingSize;
        FeatureInfo.Margin = compact ? new(20, 90, 20, 28) : new(36, 24, 36, 28);
        Actions.Orientation = width < 390 ? Orientation.Vertical : Orientation.Horizontal;
        Play.Padding = Details.Padding = compact ? new(16, 0, 16, 0) : new(23, 0, 23, 0);

        var stacked = width < 864;
        Grid.SetColumnSpan(Fonts, stacked ? 3 : 1);
        Split.Visibility = stacked ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetRow(Controls, stacked ? 1 : 0);
        Grid.SetColumn(Controls, stacked ? 0 : 2);
        Grid.SetColumnSpan(Controls, stacked ? 3 : 1);
        Samples.RowSpacing = stacked ? DesignMetrics.Size("SpaceXXL") : 0;

        var columns = width >= 1100 ? 8 : width >= 592 ? 4 : 2;
        if (Colors.ColumnDefinitions.Count == columns) return;
        Colors.ColumnDefinitions.Clear();
        Colors.RowDefinitions.Clear();
        for (var i = 0; i < columns; i++) Colors.ColumnDefinitions.Add(new());
        for (var i = 0; i < Colors.Children.Count; i++)
        {
            if (i % columns == 0) Colors.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var sample = (FrameworkElement)Colors.Children[i];
            Grid.SetRow(sample, i / columns);
            Grid.SetColumn(sample, i % columns);
        }
    }

    private static TextBlock Label(string style, string text) => new() { Style = DesignMetrics.Style(style), Text = text };

    private void AddColor(string key)
    {
        var brush = (SolidColorBrush)App.Current.Resources[key];
        var value = Label("CaptionText", "");
        value.IsTextSelectionEnabled = true;
        swatches.Add((brush, value));
        var sample = new StackPanel
        {
            Spacing = DesignMetrics.Size("SpaceXS"),
            Children =
            {
                new Border { Background = brush, Height = 48, CornerRadius = (CornerRadius)App.Current.Resources["UtilityOverlayCorner"],
                    BorderBrush = (Brush)App.Current.Resources["FineBorder"], BorderThickness = new(1), Margin = new(0, 0, 0, 4) },
                Label("MediaTitle", key), value
            }
        };
        Colors.Children.Add(sample);
    }

    private void AddType(string key, string title, string weight)
    {
        var sample = Label(key, title);
        var spec = Label("SecondaryBody", $"{weight}   /   {sample.FontSize:0.##}");
        spec.VerticalAlignment = VerticalAlignment.Center;
        spec.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetRow(sample, TypeScale.RowDefinitions.Count);
        Grid.SetRow(spec, TypeScale.RowDefinitions.Count);
        Grid.SetColumn(spec, 1);
        TypeScale.RowDefinitions.Add(new() { Height = GridLength.Auto });
        TypeScale.Children.Add(sample);
        TypeScale.Children.Add(spec);
    }

    private void ChangeTheme(object sender, RoutedEventArgs args)
    {
        if (Palette.SelectedIndex < 0) return;
        ProfileAppearance.Apply(new(ColorTheme: themes[Palette.SelectedIndex], Amoled: Black.IsChecked == true));
        foreach (var (brush, label) in swatches)
            label.Text = $"#{brush.Color.R:X2}{brush.Color.G:X2}{brush.Color.B:X2}";
    }

    private void PlayClick(object sender, RoutedEventArgs args)
    {
        playing = !playing;
        ToggleIcon.Template = PlayIcon.Template = (ControlTemplate)(playing ? Resources["PauseSymbol"] : App.Current.Resources["PlaySymbol"]);
        PlayText.Text = playing ? "Pause" : "Play";
        AutomationProperties.SetName(Play, PlayText.Text);
        AutomationProperties.SetName(Toggle, PlayText.Text);
        Status.Text = playing ? "Previewing the playing state." : "Preview paused.";
    }

    private void ChooseScene(object sender, RoutedEventArgs args)
    {
        bool playback = ReferenceEquals(sender, PlayerTab);
        FeaturedTab.SetFilterPill(!playback, "Featured");
        PlayerTab.SetFilterPill(playback, "Playback");
        Progress.Margin = new Thickness(24, 0, 24, playback ? 110 : 12);
        FeatureInfo.Visibility = playback ? Visibility.Collapsed : Visibility.Visible;
        Playback.Visibility = playback ? Visibility.Visible : Visibility.Collapsed;
    }

    private void MuteClick(object sender, RoutedEventArgs args)
    {
        var mute = SoundIcon.Glyph == "\uE767";
        SoundIcon.Glyph = mute ? "\uE74F" : "\uE767";
        AutomationProperties.SetName(Mute, mute ? "Unmute" : "Mute");
        Status.Text = mute ? "Preview muted." : "Preview unmuted.";
    }

    private void Seek(object sender, RoutedEventArgs args)
    {
        Progress.Value = Math.Clamp(Progress.Value + (ReferenceEquals(sender, Forward) ? 10 : -10), 0, 100);
        Status.Text = $"Preview position {Progress.Value:0}%.";
    }

    private void ShowProgress(object sender, RoutedEventArgs args) =>
        Progress.Visibility = Track.IsOn ? Visibility.Visible : Visibility.Collapsed;

    private void ApplyTitle(object sender, RoutedEventArgs args)
    {
        Feature.Text = Editor.Text.Trim();
        Status.Text = "Title updated in the preview.";
    }

    private void Reset(object sender, RoutedEventArgs args)
    {
        if (playing) PlayClick(sender, args);
        if (SoundIcon.Glyph == "\uE74F") MuteClick(sender, args);
        ChooseScene(FeaturedTab, args);
        Progress.Value = 34;
        Black.IsChecked = false;
        Palette.SelectedIndex = 0;
        ChangeTheme(sender, args);
        Track.IsOn = true;
        Feature.Text = Editor.Text = "After Sundown";
        Status.Text = "Preview changes stay in this window.";
    }

    private async void OpenDetails(object sender, RoutedEventArgs args)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Style = DesignMetrics.Style("SystemSettingsDialog"),
            Title = Label("DialogHeading", Feature.Text), CloseButtonText = "Close",
            Content = new StackPanel
            {
                Style = DesignMetrics.Style("DialogCard"),
                Children =
                {
                    Label("FieldLabel", "Adventure   /   1 h 48 min"),
                    Label("SecondaryBody", "A last crossing before the valley falls silent.")
                }
            }
        };
        await dialog.ShowDismissibleAsync();
    }

    internal static async Task CheckAsync(Window window, List<string> results)
    {
        var view = Show(window);
        view.SceneGlow.Active = false; // Capture the same gradient positions at both widths.
        if (!view.IsLoaded)
        {
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            view.Loaded += (_, _) => ready.TrySetResult();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        await Task.Delay(300);
        await view.CheckSelectionAsync(Check);
        CheckHovers(view, "Design gallery", Check);
        Check(view.Play.ActualHeight == 48 && Math.Abs(view.Save.ActualHeight - 40) < 1 &&
            view.Editor.ActualHeight >= 40 && view.Save.CornerRadius == (CornerRadius)App.Current.Resources["SplitPillCorner"] &&
            view.Play.CornerRadius.TopLeft == view.Play.ActualHeight / 2 && view.Save.CornerRadius.TopLeft == 20, "Media and utility action sizes and shared corners");
        Check(view.Feature.FontSize == (view.ActualWidth < 740 ? DesignMetrics.Size("CatalogHeadingSize") :
            DesignMetrics.MediaHeadingSize) && !view.Feature.IsTextTrimmed, "Display heading uses the appropriate scale once");
        Check(view.swatches.All(s => s.Value.Text.Length == 7), "All color readouts initialized");
        var accent = (SolidColorBrush)view.Save.Background;
        var tint = (SolidColorBrush)App.Current.Resources["SelectionTint"];
        var opacity = tint.Color.A;
        var surface = (SolidColorBrush)view.Background;
        var original = surface.Color;
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(view);
        await Integration.UpdatesDialog.SaveImage(bitmap, Path.Combine(AppContext.BaseDirectory, "design-system.png"));

        var glass = (AcrylicBrush)App.Current.Resources["SplitGlass"];
        var artworkGlass = (AcrylicBrush)App.Current.Resources["ArtworkGlass"];
        var rim = (LinearGradientBrush)App.Current.Resources["ArtworkRim"];
        Check(artworkGlass.TintOpacity < glass.TintOpacity && artworkGlass.FallbackColor.A == 255 &&
            glass.FallbackColor.A == 255 && rim.GradientStops[0].Color.A > rim.GradientStops[1].Color.A,
            "Artwork controls have a lighter tint, a highlighted edge and an opaque fallback");
        view.ChooseScene(view.PlayerTab, new());
        view.UpdateLayout();
        Check(view.PreviewGroup.Background == glass && view.Transport.Background == glass &&
              view.Transport.Padding == (Thickness)App.Current.Resources["SplitGroupPadding"],
            "Tab and playback groups share a glass surface and insets");
        // WinUI snaps the 1-unit stroke and 5-unit inset independently at fractional display scales.
        foreach (var group in new[] { view.PreviewGroup, view.Transport })
            Check(Math.Abs(group.CornerRadius.TopLeft * 2 - group.ActualHeight) <= 1.5,
                $"{group.Name} radius {group.CornerRadius.TopLeft} matches its {group.ActualHeight:0.##} height");
        Check(view.PlayerTab.Selected && !view.FeaturedTab.Selected &&
              view.PlayerTab.Background == accent && view.PlayerTab.Foreground == view.Save.Foreground,
            "Selected scene uses the primary ink and exposes selection");
        Check(view.Mute.ActualWidth == 40 && view.Mute.ActualHeight == 40 && view.Forward.ActualWidth == 40,
            "Volume and transport controls keep 40-unit targets");
        CheckHovers(view.Playback, "Split playback", Check);
        Check(VisualTreeHelper.GetChild(view.PlayIcon, 0) is Microsoft.UI.Xaml.Shapes.Path { Data: { } primary } &&
              VisualTreeHelper.GetChild(view.ToggleIcon, 0) is Microsoft.UI.Xaml.Shapes.Path { Data: { } transport } &&
              !ReferenceEquals(primary, transport), "Each play button has independent icon geometry");
        view.PlayClick(view.Toggle, new());
        view.Seek(view.Forward, new());
        view.UpdateLayout();
        Check(view.ToggleIcon.Template == view.PlayIcon.Template && view.Progress.Value == 44 &&
              AutomationProperties.GetName(view.Toggle) == "Pause", "Playback and featured samples share state");
        await bitmap.RenderAsync(view);
        await Integration.UpdatesDialog.SaveImage(bitmap, Path.Combine(AppContext.BaseDirectory, "design-system-playback.png"));
        view.Reset(view, new());

        foreach (var theme in view.themes)
        {
            view.Palette.SelectedIndex = Array.IndexOf(view.themes, theme);
            Check(((SolidColorBrush)view.Play.Background).Color.Equals(accent.Color) && accent.Color.Equals(ProfileAppearance.Swatch(theme)) &&
                  view.Save.Foreground == (Brush)App.Current.Resources["AccentForeground"] &&
                  ((SolidColorBrush)App.Current.Resources["AccentPressed"]).Color.Equals(accent.Color),
                $"{theme} updates realized buttons in place");
            Check(tint.Color.A == opacity && opacity is > 0 and < 255 && tint.Color.R == accent.Color.R &&
                  tint.Color.G == accent.Color.G && tint.Color.B == accent.Color.B, $"{theme} tints selection without hiding its surface");
        }

        var face = (Border)DialogPresentation.Part(view.Save, "Face")!;
        var wash = DialogPresentation.Part(view.Save, "Wash")!;
        var press = (ScaleTransform)((Grid)face.Parent).RenderTransform;
        var size = view.Save.ActualSize;
        foreach (var state in new[] { "PointerOver", "Pressed", "Normal" })
        {
            var presenter = (ContentPresenter)DialogPresentation.Part(view.Save, "ContentPresenter")!;
            VisualStateManager.GoToState(view.Save, state, true);
            await Task.Delay(250);
            Check(face.Background == accent && presenter.Foreground == (Brush)App.Current.Resources["AccentForeground"] &&
                wash.Opacity == (state == "Normal" ? 0 : 1) && view.Save.ActualSize == size &&
                (state == "Pressed" && DesktopMotion.EffectsEnabled ? press.ScaleX < 1 : press.ScaleX == 1),
                $"{state} keeps the ink, accent and target in place while the button face responds");
        }
        var reduced = DesktopMotion.Reduced;
        DesktopMotion.Reduced = true;
        VisualStateManager.GoToState(view.Save, "Pressed", true);
        Check(wash.Opacity == 1 && press.ScaleX == 1 && press.ScaleY == 1 && view.Save.ActualSize == size,
            "Reduced motion keeps press feedback without scaling the button");
        VisualStateManager.GoToState(view.Save, "Normal", false);
        CheckHover(view.Track, "Reduced motion switch", Check);
        VisualStateManager.GoToState(view.Track, "Pressed", true);
        Check(DialogPresentation.Part(view.Track, "SwitchOutline")?.Opacity == 1 &&
            DialogPresentation.Part(view.Track, "SwitchKnobOn")?.Parent is Grid
                { RenderTransform: ScaleTransform { ScaleX: 1, ScaleY: 1 } },
            "A stationary outline confirms the switch press without stretching the knob");
        VisualStateManager.GoToState(view.Track, "Normal", false);
        DesktopMotion.Reduced = reduced;
        ProfileAppearance.SetArtworkAccent(0x3020E0);
        var media = (SolidColorBrush)App.Current.Resources["CinematicAccent"];
        Check(media.Color.B > media.Color.R && media.Color.R >= 130 && !media.Color.Equals(accent.Color) &&
            view.Play.Background == accent && view.Save.Background == accent && view.FeaturedTab.Background == accent,
            "Artwork tints highlights without changing the profile's primary actions or selected tab");
        view.Black.IsChecked = true;
        view.ChangeTheme(view, new());
        Check(surface.Color.Equals(Microsoft.UI.Colors.Black), "Pure black updates the existing surface");
        ProfileAppearance.ApplyContrast(role => role is UIElementType.Window or UIElementType.HighlightText
            ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black);
        Check(media.Color.Equals(Microsoft.UI.Colors.Black) && glass.AlwaysUseFallback &&
            glass.FallbackColor.Equals(Microsoft.UI.Colors.White) &&
            ((SolidColorBrush)view.Play.Foreground).Color.Equals(Microsoft.UI.Colors.White),
            "System contrast replaces the artwork accent and its foreground together");
        ProfileAppearance.SetArtworkAccent(null);
        Check(surface.Color.Equals(Microsoft.UI.Colors.White) && accent.Color.Equals(Microsoft.UI.Colors.Black) &&
              view.SceneGlow.Visibility == Visibility.Collapsed &&
              ((SolidColorBrush)App.Current.Resources["BackdropScrim"]).Color.Equals(surface.Color) &&
              tint.Color.Equals(surface.Color) && ((SolidColorBrush)App.Current.Resources["DividerBrush"]).Color.Equals(accent.Color),
            "Contrast mode covers artwork and preserves highlight roles");
        view.Reset(view, new());
        Check(surface.Color.Equals(original) && !glass.AlwaysUseFallback && !artworkGlass.AlwaysUseFallback &&
              rim.GradientStops[0].Color.A > rim.GradientStops[1].Color.A && view.SceneGlow.Visibility == Visibility.Visible &&
              ((SolidColorBrush)App.Current.Resources["BackdropScrim"]).Color.A == 0,
            "Restoring the default profile restores the XAML brushes");
        view.Track.IsOn = false;
        Check(view.Progress.Visibility == Visibility.Collapsed, "Track switch hides the preview progress bar");
        view.Editor.Text = "   ";
        Check(!view.Save.IsEnabled, "Blank preview titles disable the action");
        view.Editor.Text = "Next episode";
        view.ApplyTitle(view, new());
        Check(view.Save.IsEnabled && view.Feature.Text == view.Editor.Text, "A valid title updates the display heading");

        view.Reset(view, new());
        var scale = view.XamlRoot.RasterizationScale;
        window.AppWindow.ResizeClient(new((int)(420 * scale), (int)(700 * scale)));
        await Task.Delay(250);
        var scroll = (ScrollViewer)window.Content;
        Check(Math.Abs(view.ActualWidth - 420) < 1 && scroll.ScrollableWidth == 0 && !view.Feature.IsTextTrimmed &&
            view.Colors.ColumnDefinitions.Count == 2 && Grid.GetRow(view.Controls) == 1 &&
            Grid.GetRow(view.Appearance) == 1, "Compact gallery stacks sections and swatches without horizontal scrolling");
        await bitmap.RenderAsync(view);
        await Integration.UpdatesDialog.SaveImage(bitmap, Path.Combine(AppContext.BaseDirectory, "design-system-compact.png"));
        view.ChooseScene(view.PlayerTab, new());
        view.UpdateLayout();
        Check(view.Mute.TransformToVisual(view.Playback).TransformPoint(new(view.Mute.ActualWidth, 0)).X <
              view.Transport.TransformToVisual(view.Playback).TransformPoint(default).X &&
              view.Transport.TransformToVisual(view.Playback).TransformPoint(new(view.Transport.ActualWidth, 0)).X <
              view.Info.TransformToVisual(view.Playback).TransformPoint(default).X, "Compact playback keeps three separate groups");

        void Check(bool passed, string message)
        {
            if (!passed) throw new InvalidOperationException(message);
            results.Add(message);
        }
    }
}

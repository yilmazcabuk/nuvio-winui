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
        SceneGlow.UseDusk();
        foreach (var key in new[] { "Surface", "ElevatedSurface", "PosterSurface", "Accent", "PrimaryText",
            "SecondaryText", "MutedText", "ErrorText" })
            AddColor(key);
        AddType("DialogHeading", "Dialog heading", "Bold");
        AddType("SectionHeading", "Section heading", "Bold");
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
        Feature.FontFamily = (FontFamily)App.Current.Resources[compact ? "CompactFilmFace" : "FilmFace"];
        Feature.FontSize = DesignMetrics.FilmHeadingSize(width);
        FeatureInfo.Margin = compact ? new(20, 150, 20, 24) : new(36, 24, 36, 24);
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
        PlayIcon.Glyph = playing ? "\uE769" : "\uE768";
        PlayText.Text = playing ? "Pause" : "Play";
        AutomationProperties.SetName(Play, PlayText.Text);
        Status.Text = playing ? "Previewing the playing state." : "Preview paused.";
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
        Check(view.Play.ActualHeight == 48 && Math.Abs(view.Save.ActualHeight - 40) < 1 &&
            view.Editor.ActualHeight >= 40 && view.Save.CornerRadius.TopLeft == 20, "Media and utility action sizes");
        Check(Math.Abs(view.Feature.FontSize - DesignMetrics.FilmHeadingSize(view.ActualWidth)) < .1 &&
            !view.Feature.IsTextTrimmed, "Display heading uses the appropriate scale once");
        Check(view.swatches.All(s => s.Value.Text.Length == 7), "All color readouts initialized");
        Check(view.Feature.FontFamily.Source.StartsWith("New York", StringComparison.Ordinal) &&
              view.Editor.FontFamily.Source.StartsWith("SF Pro Text", StringComparison.Ordinal) &&
              Label("SectionHeading", "Shelf").FontFamily.Source.StartsWith("SF Pro Display", StringComparison.Ordinal),
            "Film titles, body copy and shelf headings use their own local font families");
        var regular = (AcrylicBrush)App.Current.Resources["GlassRegular"];
        var dense = (AcrylicBrush)App.Current.Resources["GlassDense"];
        var clear = (AcrylicBrush)App.Current.Resources["GlassClear"];
        var sheen = (LinearGradientBrush)App.Current.Resources["GlassSheen"];
        Check(clear.TintOpacity < regular.TintOpacity && regular.TintOpacity < dense.TintOpacity &&
              view.Details.Background == clear && view.Details.BorderBrush == (Brush)App.Current.Resources["GlassRim"],
            "Secondary media actions use the clearest material with a separate rim");
        var accent = (SolidColorBrush)view.Save.Background;
        var tint = (SolidColorBrush)App.Current.Resources["SelectionTint"];
        var opacity = tint.Color.A;
        var surface = (SolidColorBrush)view.Background;
        var original = surface.Color;
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(view);
        await Integration.UpdatesDialog.SaveImage(bitmap, Path.Combine(AppContext.BaseDirectory, "design-system.png"));

        foreach (var theme in view.themes)
        {
            view.Palette.SelectedIndex = Array.IndexOf(view.themes, theme);
            Check(view.Play.Background == accent && accent.Color.Equals(ProfileAppearance.Swatch(theme)) &&
                  view.Save.Foreground == (Brush)App.Current.Resources["AccentForeground"] &&
                  ((SolidColorBrush)App.Current.Resources["AccentPressed"]).Color.Equals(accent.Color),
                $"{theme} updates realized buttons in place");
            Check(tint.Color.A == opacity && opacity is > 0 and < 255 && tint.Color.R == accent.Color.R &&
                  tint.Color.G == accent.Color.G && tint.Color.B == accent.Color.B, $"{theme} tints selection without hiding its surface");
            Check(clear.FallbackColor.Equals(((SolidColorBrush)App.Current.Resources["ElevatedSurface"]).Color) &&
                  regular.FallbackColor.Equals(clear.FallbackColor) && dense.FallbackColor.Equals(clear.FallbackColor),
                $"{theme} keeps the raised surface when transparency is unavailable");
        }

        foreach (var state in new[] { "PointerOver", "Pressed" })
        {
            var presenter = (ContentPresenter)DialogPresentation.Part(view.Save, "ContentPresenter")!;
            VisualStateManager.GoToState(view.Save, state, false);
            await Task.Delay(150);
            Check(presenter.Background == (Brush)App.Current.Resources["Accent" + state] &&
                presenter.Foreground == (Brush)App.Current.Resources["AccentForeground"], $"{state} uses profile ink and fill");
        }
        VisualStateManager.GoToState(view.Save, "Normal", false);
        var glassContent = (ContentPresenter)DialogPresentation.Part(view.Details, "ContentPresenter")!;
        foreach (var state in new[] { "PointerOver", "Pressed" })
        {
            VisualStateManager.GoToState(view.Details, state, false);
            await Task.Delay(50);
            Check(glassContent.Background == (Brush)App.Current.Resources[state == "Pressed" ? "GlassPressed" : "GlassHover"] &&
                view.Details.ActualHeight == 48, $"{state} changes only the wash on the glass button");
        }
        VisualStateManager.GoToState(view.Details, "Normal", false);
        view.Details.IsEnabled = false;
        await Task.Delay(50);
        Check(((Grid)DialogPresentation.Part(view.Details, "Lens")!).Background == (Brush)App.Current.Resources["PosterSurface"] &&
              DialogPresentation.Part(view.Details, "Reflection")!.Visibility == Visibility.Collapsed,
            "Disabled glass removes highlights and uses an opaque fill");
        view.Details.IsEnabled = true;
        view.Black.IsChecked = true;
        view.ChangeTheme(view, new());
        Check(surface.Color.Equals(Microsoft.UI.Colors.Black), "Pure black updates the existing surface");
        ProfileAppearance.ApplyContrast(role => role is UIElementType.Window or UIElementType.HighlightText
            ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black);
        Check(surface.Color.Equals(Microsoft.UI.Colors.White) && accent.Color.Equals(Microsoft.UI.Colors.Black) &&
              view.SceneGlow.Visibility == Visibility.Collapsed &&
              ((SolidColorBrush)App.Current.Resources["BackdropScrim"]).Color.Equals(surface.Color) &&
              tint.Color.Equals(surface.Color) && ((SolidColorBrush)App.Current.Resources["DividerBrush"]).Color.Equals(accent.Color),
            "Contrast mode covers artwork and preserves highlight roles");
        Check(clear.AlwaysUseFallback && dense.AlwaysUseFallback && regular.AlwaysUseFallback &&
              dense.FallbackColor.Equals(surface.Color) && sheen.Opacity == 0 &&
              ((Brush)App.Current.Resources["GlassHover"]).Opacity == 0 &&
              ((Brush)App.Current.Resources["GlassPressed"]).Opacity == 0,
            "Contrast forces opaque system colors and suppresses reflections");
        view.Reset(view, new());
        Check(surface.Color.Equals(original) && !clear.AlwaysUseFallback && sheen.Opacity == 1 &&
              view.SceneGlow.Visibility == Visibility.Visible &&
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
            view.Feature.FontFamily.Source.StartsWith("New York Large", StringComparison.Ordinal) &&
            view.Feature.FontSize == DesignMetrics.Size("CompactFilmHeadingSize") &&
            view.Colors.ColumnDefinitions.Count == 2 && Grid.GetRow(view.Controls) == 1 &&
            Grid.GetRow(view.Appearance) == 1, "Compact gallery stacks sections and swatches without horizontal scrolling");
        await bitmap.RenderAsync(view);
        await Integration.UpdatesDialog.SaveImage(bitmap, Path.Combine(AppContext.BaseDirectory, "design-system-compact.png"));

        void Check(bool passed, string message)
        {
            if (!passed) throw new InvalidOperationException(message);
            results.Add(message);
        }
    }
}

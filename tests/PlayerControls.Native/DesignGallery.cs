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
    }

    internal static DesignGallery Show(Window window)
    {
        var gallery = new DesignGallery { Width = 1120 };
        window.Title = "Nuvio design system";
        window.Content = new ScrollViewer
        {
            Content = gallery,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            HorizontalScrollMode = ScrollMode.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = gallery.Background
        };
        gallery.Loaded += (_, _) =>
        {
            var scale = gallery.XamlRoot.RasterizationScale;
            var work = DisplayArea.GetFromWindowId(window.AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            window.AppWindow.ResizeClient(new(Math.Min((int)(gallery.Width * scale), work.Width - 64),
                Math.Min((int)Math.Ceiling(gallery.ActualHeight * scale), work.Height - 96)));
        };
        window.Activate();
        return gallery;
    }

    private static TextBlock Label(string style, string text) => new() { Style = DesignMetrics.Style(style), Text = text };

    private void AddColor(string key)
    {
        var brush = (SolidColorBrush)App.Current.Resources[key];
        var value = Label("CaptionText", "");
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
        Grid.SetColumn(sample, Colors.ColumnDefinitions.Count);
        Colors.ColumnDefinitions.Add(new());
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
        if (!view.IsLoaded)
        {
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            view.Loaded += (_, _) => ready.TrySetResult();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        await Task.Delay(300);
        Check(view.Play.ActualHeight == 48 && Math.Abs(view.Save.ActualHeight - 40) < 1 &&
            view.Editor.ActualHeight >= 40 && view.Save.CornerRadius.TopLeft == 4, "Media and utility action sizes");
        Check(view.Feature.FontSize == DesignMetrics.MediaHeadingSize && !view.Feature.IsTextTrimmed,
            "Display heading uses the desktop scale once");
        Check(view.swatches.All(s => s.Value.Text.Length == 7), "All color readouts initialized");
        var accent = (SolidColorBrush)view.Save.Background;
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
        view.Black.IsChecked = true;
        view.ChangeTheme(view, new());
        Check(surface.Color.Equals(Microsoft.UI.Colors.Black), "Pure black updates the existing surface");
        ProfileAppearance.ApplyContrast(role => role is UIElementType.Window or UIElementType.HighlightText
            ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black);
        Check(surface.Color.Equals(Microsoft.UI.Colors.White) && accent.Color.Equals(Microsoft.UI.Colors.Black) &&
              ((SolidColorBrush)App.Current.Resources["BackdropScrim"]).Color.Equals(surface.Color),
            "Contrast mode covers artwork and preserves highlight roles");
        view.Reset(view, new());
        Check(surface.Color.Equals(original) && ((SolidColorBrush)App.Current.Resources["BackdropScrim"]).Color.A == 0,
            "Restoring the default profile restores the XAML brushes");
        view.Track.IsOn = false;
        Check(view.Progress.Visibility == Visibility.Collapsed, "Track switch hides the preview progress bar");
        view.Editor.Text = "   ";
        Check(!view.Save.IsEnabled, "Blank preview titles disable the action");
        view.Editor.Text = "Next episode";
        view.ApplyTitle(view, new());
        Check(view.Save.IsEnabled && view.Feature.Text == view.Editor.Text, "A valid title updates the display heading");

        void Check(bool passed, string message)
        {
            if (!passed) throw new InvalidOperationException(message);
            results.Add(message);
        }
    }
}

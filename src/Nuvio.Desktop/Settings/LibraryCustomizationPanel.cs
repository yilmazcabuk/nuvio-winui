using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Settings;

public sealed partial class LibraryCustomizationPanel : UserControl
{
    private readonly ComboBox shape = Choice("Poster style", "Portrait", "Landscape", "Square", "Minimal");
    private readonly ComboBox hover = Choice("Pointer effect", "Zoom", "Lift", "Highlight", "None");
    private readonly ComboBox progress = Choice("Progress indicator", "Thin bar", "Thick bar", "Circle", "Hidden");
    private readonly CheckBox automatic = new() { Content = "Use layout size" };
    private readonly Slider width = new() { Minimum = 96, Maximum = 320, StepFrequency = 1, TickFrequency = 16 };
    private readonly TextBlock caption = new() { Style = DesignMetrics.Style("FieldLabel") };
    private readonly CheckBox watched = new() { Content = "Watched" };
    private readonly CheckBox ratings = new() { Content = "Ratings" };
    private readonly CheckBox shelves = new() { Content = "Show watched and ratings on Home too" };
    private readonly CheckBox resolution = new() { Content = "Resolution when known" };
    private readonly CheckBox episodes = new() { Content = "New episodes from Next Up" };
    private bool updating;

    public LibraryCustomizationPanel()
    {
        IsTabStop = false;
        AutomationProperties.SetName(width, "Poster width");
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(shape);
        stack.Children.Add(automatic);
        stack.Children.Add(caption);
        stack.Children.Add(width);
        stack.Children.Add(hover);
        stack.Children.Add(progress);
        stack.Children.Add(new TextBlock
        {
            Text = "Poster badges", Style = DesignMetrics.Style("FieldLabel"), Margin = new Thickness(0, 6, 0, 0)
        });
        foreach (var box in new[] { watched, ratings, shelves, resolution, episodes }) stack.Children.Add(box);
        stack.Children.Add(new TextBlock
        {
            Text = "Create smart collections in Library → More → Saved views.",
            Style = DesignMetrics.Style("CaptionText"), TextWrapping = TextWrapping.Wrap
        });
        Content = new Border { Style = DesignMetrics.Style("SettingsCard"), Padding = new Thickness(16), Child = stack };
        foreach (var choice in new[] { shape, hover, progress }) choice.SelectionChanged += (_, _) => Update();
        foreach (var box in new[] { automatic, watched, ratings, shelves, resolution, episodes }) box.Click += (_, _) => Update();
        width.ValueChanged += (_, _) => Update();
        Value = new();
    }

    public event Action? Changed;
    private LibraryCustomization Read() => new((PosterStyle)shape.SelectedIndex,
        automatic.IsChecked == true ? 0 : (int)width.Value, (PosterHover)hover.SelectedIndex,
        (PosterProgress)progress.SelectedIndex, watched.IsChecked == true, ratings.IsChecked == true,
        resolution.IsChecked == true, episodes.IsChecked == true, shelves.IsChecked == true);

    public LibraryCustomization Value
    {
        get => Read();
        set
        {
            updating = true;
            shape.SelectedIndex = (int)value.Style;
            automatic.IsChecked = value.PosterWidth == 0;
            width.Value = value.PosterWidth == 0 ? 156 : value.PosterWidth;
            hover.SelectedIndex = (int)value.Hover;
            progress.SelectedIndex = (int)value.Progress;
            watched.IsChecked = value.ShowWatched;
            ratings.IsChecked = value.ShowRatings;
            shelves.IsChecked = value.ShowShelfBadges;
            resolution.IsChecked = value.ShowResolution;
            episodes.IsChecked = value.ShowNewEpisodes;
            Update();
            updating = false;
        }
    }

    private void Update()
    {
        width.Visibility = caption.Visibility = automatic.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
        caption.Text = $"Poster width · {(int)width.Value} px";
        if (!updating) Changed?.Invoke();
    }

    private static ComboBox Choice(string label, params string[] items) => new()
    {
        Header = label, ItemsSource = items, HorizontalAlignment = HorizontalAlignment.Stretch,
        Style = DesignMetrics.Style("DialogChoice")
    };
}

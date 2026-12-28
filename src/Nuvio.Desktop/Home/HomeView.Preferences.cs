using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Nuvio.Desktop.Settings;
using global::Windows.UI;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private IReadOnlyList<string> renderedSearches = [];

    internal void RefreshColors()
    {
        ApplyProfileAppearance();
        frostedNavigation = null;
        LayoutNavigation();
        UpdatePager();
    }

    private void ApplyProfileAppearance()
    {
        if (!IsLoaded || model.Lifetime.IsCancellationRequested) return;
        var background = ProfileAppearance.Apply(model.Settings.Current);
        var acrylic = (AcrylicBrush)Resources["NavigationFrost"];
        acrylic.TintColor = acrylic.FallbackColor = ((SolidColorBrush)Brush("ElevatedSurface")).Color;
        UpdateTitleArtwork();
        var contrast = ProfileAppearance.Contrast.HighContrast;
        HeadingShadow.Visibility = SynopsisShadow.Visibility = contrast ? Visibility.Collapsed : Visibility.Visible;
        Dots.Background = contrast ? Brush("BackdropScrim") : null;
        foreach (var rectangle in Artwork.Children.OfType<Rectangle>())
        {
            if (rectangle.Fill is not LinearGradientBrush gradient) continue;
            foreach (var stop in gradient.GradientStops)
            {
                var color = Color.FromArgb(stop.Color.A, background.R, background.G, background.B);
                if (!stop.Color.Equals(color)) stop.Color = color;
            }
        }
        RefreshSearches();
    }

    private void UpdateTitleArtwork()
    {
        // Artwork cannot follow the user's contrast colors. Show the accessible text title instead.
        var contrast = ProfileAppearance.Contrast.HighContrast;
        TitleArtwork.Visibility = contrast ? Visibility.Collapsed : Visibility.Visible;
        TextHeading.Visibility = contrast || TitleArtwork.Height == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ClearSearches(object sender, RoutedEventArgs args) => UpdateSearches(null);

    private async void UpdateSearches(string? query)
    {
        try
        {
            if (query == null) await model.Settings.ClearSearchesAsync(model.Lifetime);
            else await model.Settings.RecordSearchAsync(query, model.Results.Count > 0, model.Lifetime);
            if (!model.Lifetime.IsCancellationRequested) RefreshSearches();
        }
        catch (OperationCanceledException) when (model.Lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            if (!model.Lifetime.IsCancellationRequested) model.Error = "Couldn't update recent searches on this PC.";
        }
    }

    private void RefreshSearches()
    {
        var searches = model.Settings.RecentSearches;
        var hidden = RecentQueries.Visibility == Visibility.Collapsed;
        RecentQueries.Visibility = active == SearchTab && string.IsNullOrWhiteSpace(SearchText) &&
            searches.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (hidden && RecentQueries.Visibility == Visibility.Visible) DesktopMotion.Reveal(RecentQueries);
        if (ReferenceEquals(renderedSearches, searches)) return;
        renderedSearches = searches;
        QueryChips.Children.Clear();
        foreach (var text in searches)
        {
            var chip = new Button
            {
                Style = DesignMetrics.Style("FilterPill"),
                Content = new TextBlock { Text = text, MaxWidth = 190, TextTrimming = TextTrimming.CharacterEllipsis }
            };
            AutomationProperties.SetName(chip, text);
            chip.Click += (_, _) =>
            {
                Search(text);
                SearchFocusRequested?.Invoke();
            };
            QueryChips.Children.Add(chip);
        }
    }
}

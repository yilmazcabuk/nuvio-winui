using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Nuvio.Desktop.Settings;
using global::Windows.System;
using global::Windows.UI;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private IReadOnlyList<string> renderedSearches = [];

    private void InitializeProfileAppearance()
    {
        if (model.Membership is { } membership)
        {
            var queue = DispatcherQueue;
            void Refresh() => queue.TryEnqueue(ApplyProfileAppearance);
            Loaded += (_, _) => membership.Changed += Refresh;
            Unloaded += (_, _) => membership.Changed -= Refresh;
        }
        Query.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => RefreshSearches());
        Query.TextChanged += (_, _) => RefreshSearches();
        ResultGrid.ItemClick += (_, _) =>
        {
            if (ReferenceEquals(active, SearchTab)) UpdateSearches(Query.Text);
        };
    }

    private void ApplyProfileAppearance()
    {
        if (!IsLoaded || model.Lifetime.IsCancellationRequested) return;
        var background = ProfileAppearance.Apply(model.Settings.Current, model.Membership);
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

    private void RememberSubmittedQuery(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == VirtualKey.Enter && !args.KeyStatus.WasKeyDown)
            UpdateSearches(Query.Text);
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
        RecentQueries.Visibility = Query.Visibility == Visibility.Visible && string.IsNullOrWhiteSpace(Query.Text) &&
            searches.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (ReferenceEquals(renderedSearches, searches)) return;
        renderedSearches = searches;
        QueryChips.Children.Clear();
        foreach (var text in searches)
        {
            var chip = new Button
            {
                Style = (Style)Microsoft.UI.Xaml.Application.Current.Resources["DialogAction"],
                Content = new TextBlock { Text = text, MaxWidth = 190, TextTrimming = TextTrimming.CharacterEllipsis },
                Padding = new Thickness(16, 0, 16, 0)
            };
            AutomationProperties.SetName(chip, text);
            chip.Click += (_, _) =>
            {
                Query.Text = text;
                Query.SelectionStart = text.Length;
                Query.Focus(FocusState.Programmatic);
            };
            QueryChips.Children.Add(chip);
        }
    }
}

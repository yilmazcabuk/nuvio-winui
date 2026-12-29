using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Details;
using Nuvio.Application.Localization;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Metadata;

namespace Nuvio.Desktop.Details;

public sealed partial class DetailsView
{
    internal event Action<LibraryTitle, Task<DetailResult>, CreditItem>? PersonRequested;
    private Task<DetailResult>? creditSource;

    private void OpenPerson(object sender, RoutedEventArgs args)
    {
        if (creditSource != null && sender is Button { DataContext: CreditItem person })
            PersonRequested?.Invoke(titleDetails?.Title ?? Entry.Title, creditSource, person);
    }

    private async Task FillCreditsAsync(DetailResult result, CreditItem[] items, CancellationToken ct)
    {
        if (service == null) return;
        var identities = service.WithCharactersAsync(result, ct);
        creditSource = identities;
        var photos = items.Where(person => person.Photo == null).Select(LoadPortraitAsync);
        try
        {
            await Task.WhenAll(photos.Append(LoadCharactersAsync()));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }

        async Task LoadPortraitAsync(CreditItem person)
        {
            await person.LoadPhotoAsync(service, result, ct);
            var enriched = await identities;
            if (ct.IsCancellationRequested || ReferenceEquals(result, enriched)) return;
            // A title-specific person ID can resolve a name that had several matching photos.
            if (enriched.Data.CreditProfiles.Any(p => p.ImdbId != null &&
                p.Name.Equals(person.Name, StringComparison.OrdinalIgnoreCase)))
                await person.LoadPhotoAsync(service, enriched, ct);
        }

        async Task LoadCharactersAsync()
        {
            var enriched = await identities;
            if (ct.IsCancellationRequested || ReferenceEquals(result, enriched)) return;
            if (enriched.WikipediaPageId is > 0 and var pageId)
            {
                if (Credits.Text.Length > 0) Credits.Inlines.Add(new Run { Text = "   ·   " });
                AddSource("Wikipedia", $"https://en.wikipedia.org/?curid={pageId}");
                Credits.Inlines.Add(new Run { Text = "  " });
                AddSource("CC BY-SA 4.0", "https://creativecommons.org/licenses/by-sa/4.0/");
                Credits.Visibility = Visibility.Visible;
            }
            foreach (var item in items.Where(item => item.Role.Length == 0))
                item.SetCharacter(enriched.Data.CreditProfiles.FirstOrDefault(p =>
                    p.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase))?.Character);
        }
    }

    private void AddSource(string label, string url)
    {
        var link = new Hyperlink
        {
            NavigateUri = new Uri(url), Foreground = (Brush)App.Current.Resources["SecondaryText"],
            FontSize = DesignMetrics.Size("CaptionSize")
        };
        link.Inlines.Add(new Run { Text = label });
        Credits.Inlines.Add(link);
    }

    private CreditItem[] ShowCredits(TitleDetails data, bool series)
    {
        var people = CreditItem.From(data, series);
        var template = (DataTemplate)Resources["CreditTemplate"];
        People.Children.Clear();
        foreach (var person in people)
            People.Children.Add(new ContentPresenter { Content = person, ContentTemplate = template });
        People.Visibility = Show(people.Length > 0);
        // The grid can still be collapsed on its first layout. Start with the actual page width.
        ArrangePeople(PageScroll.ViewportWidth - Supplement.Padding.Left - Supplement.Padding.Right, rebuild: true);

        Credits.Inlines.Clear();
        Credits.Text = string.Join("   ·   ", new[]
        {
            data.OriginalTitle != data.Title.Name ? data.OriginalTitle : null, data.Country, data.Certification
        }.Where(text => !string.IsNullOrWhiteSpace(text)));
        Credits.Visibility = Show(Credits.Text.Length > 0);
        SeriesCreditsHeading.Visibility = Show(series);
        CreditSection.Visibility = Show(people.Length > 0 || Credits.Text.Length > 0);
        return people;
    }

    private void PeopleSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (args.PreviousSize.Width != args.NewSize.Width) ArrangePeople(args.NewSize.Width);
    }

    // Wrap without a nested scroller. Auto-sized rows accommodate wrapped names and Windows text scaling.
    private void ArrangePeople(double width, bool rebuild = false)
    {
        var count = People.Children.Count;
        if (count == 0) return;
        var columns = Math.Clamp((int)((width + People.ColumnSpacing) / (148 + People.ColumnSpacing)), 1, count);
        if (!rebuild && People.ColumnDefinitions.Count == columns) return;
        People.ColumnDefinitions.Clear();
        People.RowDefinitions.Clear();
        for (var column = 0; column < columns; column++)
            People.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 180 });
        for (var index = 0; index < count; index++)
        {
            if (index % columns == 0) People.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var person = (ContentPresenter)People.Children[index];
            Grid.SetRow(person, index / columns);
            Grid.SetColumn(person, index % columns);
        }
    }
}

public sealed class CreditItem(string name, string role, string? photo) : ObservableObject
{
    public string Name => name;
    public string Role => role;
    public string Label => Role.Length == 0 ? Name : $"{Name} · {Role}";
    internal void SetCharacter(string? character)
    {
        if (string.IsNullOrWhiteSpace(character) || Role.Length > 0) return;
        role = character;
        OnPropertyChanged(nameof(Role));
        OnPropertyChanged(nameof(Label));
    }
    public string? Photo { get => photo; private set => SetProperty(ref photo, value); }
    public string Initials
    {
        get
        {
            var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var first = StringInfo.GetNextTextElement(parts[0]);
            return (parts.Length == 1 ? first : first + StringInfo.GetNextTextElement(parts[^1])).ToUpperInvariant();
        }
    }

    internal static CreditItem[] From(TitleDetails data, bool series)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var director = UiStrings.Current[series ? LabelKey.PersonRoleCreator : LabelKey.DetailsDirector];
        return data.Directors.Concat(data.Cast.Take(12)).Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(comparer).Select(name =>
            {
                var profile = data.CreditProfiles.FirstOrDefault(p => comparer.Equals(p.Name, name));
                var role = data.Directors.Contains(name, comparer) ? director : profile?.Character ?? "";
                return new CreditItem(name, role, profile?.Photo);
            }).ToArray();
    }

    internal async Task LoadPhotoAsync(DetailService service, DetailResult result, CancellationToken ct)
    {
        try
        {
            var source = await service.PortraitAsync(result, Name, ct);
            if (!ct.IsCancellationRequested) Photo = source;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }
}

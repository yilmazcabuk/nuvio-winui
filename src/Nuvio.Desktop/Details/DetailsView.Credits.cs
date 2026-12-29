using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Details;
using Nuvio.Application.Localization;
using Nuvio.Domain.Metadata;

namespace Nuvio.Desktop.Details;

public sealed partial class DetailsView
{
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
    public string Label => $"{Name} · {Role}";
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
        var cast = UiStrings.Current[LabelKey.SettingsMetaCast];
        return data.Directors.Concat(data.Cast.Take(12)).Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(comparer).Select(name =>
            {
                var profile = data.CreditProfiles.FirstOrDefault(p => comparer.Equals(p.Name, name));
                var role = profile?.Character ?? cast;
                if (data.Directors.Contains(name, comparer))
                    role = data.Cast.Contains(name, comparer) ? $"{director} · {role}" : director;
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

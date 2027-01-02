using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private readonly Dictionary<string, ContentPresenter> rowHosts = [];
    internal event Action<Guid>? PlayDownloadRequested;
    private bool BannerVisible => model.Settings.Current.Home.BannerHeight != 0 && model.Featured != null;

    private void RefreshHomeRows()
    {
        var wanted = new List<UIElement>();
        var used = new HashSet<string>();
        foreach (var row in model.VisibleRows())
        {
            switch (row.Id)
            {
                case "recent": wanted.Add(RecentSection); break;
                case "upcoming": wanted.Add(UpcomingSection); break;
                case "saved": wanted.Add(SavedSection); break;
                case "tracked": wanted.Add(TrackedSection); break;
                default:
                    if (row.Source is CollectionShelf { Items.Length: 0 }) continue;
                    used.Add(row.Id);
                    if (!rowHosts.TryGetValue(row.Id, out var presenter))
                    {
                        var key = row.Source is CatalogShelf ? "CatalogsTemplate" : "FoldersTemplate";
                        rowHosts[row.Id] = presenter = new ContentPresenter
                        {
                            HorizontalContentAlignment = HorizontalAlignment.Stretch,
                            ContentTemplate = (DataTemplate)Resources[key]
                        };
                    }
                    presenter.Content = row.Source;
                    wanted.Add(presenter);
                    break;
            }
        }

        // Retain existing grids during a refresh so keyboard focus and horizontal paging survive.
        foreach (var id in rowHosts.Keys.Except(used).ToArray()) rowHosts.Remove(id);
        var children = Shelves.Children;
        foreach (var obsolete in children.Except(wanted).ToArray()) children.Remove(obsolete);
        for (var index = 0; index < wanted.Count; index++)
        {
            if (index < children.Count && children[index] == wanted[index]) continue;
            if (children.Contains(wanted[index])) children.Remove(wanted[index]);
            children.Insert(index, wanted[index]);
        }
        UpdateEmptyHome();
    }

    private void UpdateEmptyHome()
    {
        EmptyHomeAction.Visibility = !BannerVisible && !Shelves.Children.Any(child =>
            child.Visibility == Visibility.Visible && child is not ContentPresenter { Content: CatalogShelf { Visible: Visibility.Collapsed } })
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyBanner()
    {
        model.Featured?.Apply(model.Settings.Current.Home);
        Hero.Visibility = Artwork.Visibility = BannerVisible ? Visibility.Visible : Visibility.Collapsed;
        UpdateTitleArtwork();
        UpdateEmptyHome();
    }
}

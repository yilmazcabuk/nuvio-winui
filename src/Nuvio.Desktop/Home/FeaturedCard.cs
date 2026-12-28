using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Domain.Accounts;
using Nuvio.Windows.Artwork;

namespace Nuvio.Desktop.Home;

internal sealed class FeaturedCard(TitleCard card) : ObservableObject
{
    private LibraryTitle preview = card.Entry.Preview();
    private FeaturedMetadata? metadata;
    private FeaturedMetadata Labels => metadata ??= FeaturedMetadata.From(preview, UiStrings.Current, Entry.File != null);
    public LibraryEntry Entry => card.Entry;
    public string Name => card.Name;
    public LandscapeArtwork Backdrop => card.Backdrop;
    public string? VideoPath => card.VideoPath;
    public string? Logo => preview.Logo ?? Backdrop.TitleLogo;
    public string Description => preview.Description ?? "";
    public string Metadata => Labels.Summary;
    public string Status => Labels.Status;
    public string Rating => Labels.Rating;
    public Visibility HasDescription => Show(!string.IsNullOrWhiteSpace(Description));
    public Visibility HasStatus => Show(Status.Length > 0);
    public Visibility HasRating => Show(Rating.Length > 0);
    public Visibility HasPrimaryRating => Show(Labels.InlineRating);
    public Visibility HasSecondaryRating => Show(Rating.Length > 0 && !Labels.InlineRating);
    public Visibility HasStatusSeparator => Show(Status.Length > 0 && Rating.Length > 0);
    public Visibility HasSecondaryRow => Show(Status.Length > 0 || HasSecondaryRating == Visibility.Visible);

    private static Visibility Show(bool present) => present ? Visibility.Visible : Visibility.Collapsed;

    public void ShowDetails(LibraryTitle details)
    {
        var updated = preview.FillPreview(details);
        if (updated == preview) return;
        preview = updated;
        metadata = null;
        OnPropertyChanged(string.Empty);
    }
}

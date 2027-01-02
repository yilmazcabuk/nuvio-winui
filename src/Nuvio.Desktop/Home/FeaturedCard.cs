using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Nuvio.Application.Details;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Settings;
using Nuvio.Desktop.Streams;
using Nuvio.Windows.Artwork;

namespace Nuvio.Desktop.Home;

internal sealed class FeaturedCard(TitleCard card) : ObservableObject
{
    private LibraryTitle preview = card.Entry.Preview();
    private FeaturedMetadata? metadata;
    private HomeCustomization options = new();
    private FeaturedMetadata Labels => metadata ??= FeaturedMetadata.From(preview, UiStrings.Current, Entry.File != null, options);
    public LibraryEntry Entry => card.Entry;
    public string Name => card.Name;
    public LandscapeArtwork Backdrop => card.Backdrop;
    public string? VideoPath => card.VideoPath;
    public string? Logo => preview.Logo ?? Backdrop.TitleLogo;
    public string Description => preview.Description ?? "";
    internal bool NeedsDetails => options.ShowSynopsis && string.IsNullOrWhiteSpace(Description) ||
        options.ShowYear && string.IsNullOrWhiteSpace(preview.ReleaseInfo) ||
        options.ShowRuntime && string.IsNullOrWhiteSpace(preview.Runtime) ||
        options.ShowGenres && preview.Genres.Length == 0 ||
        options.ShowRatings && preview.ImdbRating is not (> 0 and <= 10);
    public string Metadata => options.ShowRuntime && Entry is { File: not null, Progress.DurationMs: > 0 } &&
        Entry.Progress is { } progress ? $"{Labels.Summary}  •  {PlaybackLabels.Clock(progress.DurationMs)}" : Labels.Summary;
    private PlaybackLabels Playback => field ??= new(Entry);
    public bool CanPlay => Playback.CanOpen && !Entry.IsUpcoming;
    public string PlayAction => Playback.Action.Length > 0 ? Playback.Action : UiStrings.Current[LabelKey.ActionPlay];
    public string SaveAction => UiStrings.Current[Entry.InLibrary ? LabelKey.HeroRemoveFromLibrary : LabelKey.HeroAddToLibrary];
    public Visibility LocalProgress => Show(Entry.File != null && Entry.CanResume && card.Percent > 0);
    public double LocalPercent => card.Percent;
    public string Status => Labels.Status;
    public string Rating => Labels.Rating;
    public Tomatometer? Critics { get; private set; }
    public Visibility HasDescription => Show(options.ShowSynopsis && !string.IsNullOrWhiteSpace(Description));
    public Visibility HasStatus => Show(Status.Length > 0);
    public Visibility HasRating => Show(Rating.Length > 0);
    public Visibility HasPrimaryRating => Show(Labels.InlineRating);
    public Visibility HasSecondaryRating => Show(options.ShowRatings && (Rating.Length > 0 || Critics != null) && !Labels.InlineRating);
    public double BadgeSpacing => HasStatus == Visibility.Visible && HasSecondaryRating == Visibility.Visible
        ? DesignMetrics.Size("SpaceM") : 0;
    public Visibility HasSecondaryRow => Show(Status.Length > 0 || HasSecondaryRating == Visibility.Visible);

    private static Visibility Show(bool present) => present ? Visibility.Visible : Visibility.Collapsed;

    public void Apply(HomeCustomization value)
    {
        if (value == options) return;
        options = value;
        metadata = null;
        OnPropertyChanged(string.Empty);
    }

    public void ShowCritics(Tomatometer score)
    {
        Critics = score;
        OnPropertyChanged(string.Empty);
    }

    public void ShowDetails(LibraryTitle details)
    {
        var updated = preview.FillPreview(details);
        if (updated == preview) return;
        preview = updated;
        metadata = null;
        OnPropertyChanged(string.Empty);
    }
}

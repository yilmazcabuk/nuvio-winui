using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Nuvio.Application.Library;
using Nuvio.Domain.Settings;
using Nuvio.Domain.Streams;
using Nuvio.Windows.Artwork;

namespace Nuvio.Desktop.Home;

// One layout per feed. A breakpoint change updates the realized cards without restarting metadata work.
internal sealed class ContinuationLayout : ObservableObject
{
    internal sealed record Dimensions(double Width, double Height, double Strip, double Pad, double Gap,
        double Title, double Metadata, double Progress, double ProgressLabel, double PosterTitle,
        double PosterMetadata, double PosterTitleHeight, double CardWidth)
    {
        public double CardHeight => Math.Round(CardWidth * 9 / 16);
        public Thickness Padding => new(Pad);
        public Thickness Spacing => new(0, 0, Gap, 0);
    }

    private static readonly Dimensions Compact = new(280, 120, 80, 12, 16, 17, 14, 4, 12, 15, 13, 38, 244);
    private static readonly Dimensions Medium = new(320, 130, 85, 12, 16, 18, 15, 4, 13, 15, 13, 38, 280);
    private static readonly Dimensions Regular = new(350, 140, 90, 14, 16, 19, 16, 5, 14, 16, 14, 40, 300);
    private static readonly Dimensions Large = new(400, 160, 100, 16, 16, 22, 17, 6, 15, 17, 15, 40, 324);
    private Dimensions size = Regular;
    public Dimensions Size => size;

    public bool Resize(double width) => SetProperty(ref size, width switch
    {
        >= 1440 => Large,
        >= 1024 => Regular,
        >= 768 => Medium,
        _ => Compact
    }, nameof(Size));
}

internal sealed class ContinuationCard(LibraryEntry entry, ContinuationLayout layout, ProfileSettings preferences)
    : TitleCard(entry), INotifyPropertyChanged
{
    private Episode? metadata;
    public event PropertyChangedEventHandler? PropertyChanged;

    public void ShowResumeArtwork(Episode episode)
    {
        metadata = episode;
        PropertyChanged?.Invoke(this, new(string.Empty));
    }

    public ContinuationLayout Layout => layout;
    public string WatchedLabel => $"{Math.Clamp(Math.Round(Percent, MidpointRounding.AwayFromZero), 1, 99)}% watched";
    private Episode? DisplayedEpisode => Entry.NextEpisode ?? metadata;
    public string EpisodeTitle => DisplayedEpisode?.Title ?? "";
    public Visibility HasEpisodeTitle => EpisodeTitle.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    private string? Thumbnail => preferences.UseEpisodeThumbnails ? DisplayedEpisode?.Thumbnail : null;
    public bool Obscure => LibraryQuery.ShouldBlurThumbnail(Entry, DisplayedEpisode, preferences);
    public LandscapeArtwork ContinuationImage => Thumbnail is { } still ? Backdrop with { Thumbnail = still } : Backdrop;
    public string? WideImage => Thumbnail ?? Cover;
}

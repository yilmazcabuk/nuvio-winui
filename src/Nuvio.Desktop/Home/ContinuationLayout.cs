using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Nuvio.Application.Library;
using Nuvio.Domain.Settings;
using Nuvio.Domain.Streams;

namespace Nuvio.Desktop.Home;

// One layout per feed. A breakpoint change updates the realized cards without restarting metadata work.
internal sealed class ContinuationLayout : ObservableObject
{
    internal sealed record Dimensions(double Width, double Height, double Strip, double Pad, double Gap,
        double Title, double Metadata, double Progress)
    {
        public Thickness Padding => new(Pad);
        public Thickness Spacing => new(0, 0, Gap, 0);
    }

    private static readonly Dimensions Compact = new(280, 120, 80, 12, 16, 17.28, 14.04, 4);
    private static readonly Dimensions Medium = new(320, 130, 85, 12, 16, 18.36, 15.12, 4);
    private static readonly Dimensions Regular = new(350, 140, 90, 14, 18, 19.44, 16.20, 5);
    private static readonly Dimensions Large = new(400, 160, 100, 16, 20, 21.60, 17.28, 6);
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
    private Episode? DisplayedEpisode => Entry.NextEpisode ?? metadata;
    public string EpisodeTitle => DisplayedEpisode?.Title ?? "";
    public Visibility HasEpisodeTitle => EpisodeTitle.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    private string? Thumbnail => preferences.UseEpisodeThumbnails ? DisplayedEpisode?.Thumbnail : null;
    public bool Obscure => LibraryQuery.ShouldBlurThumbnail(Entry, DisplayedEpisode, preferences);
    public string? ContinuationImage => Thumbnail ?? Backdrop;
    public string? WideImage => Thumbnail ?? Cover;
}

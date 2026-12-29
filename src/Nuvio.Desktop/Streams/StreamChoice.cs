using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Nuvio.Application.Localization;
using Nuvio.Application.Streams;
using Nuvio.Domain.Downloads;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Streams;

namespace Nuvio.Desktop.Streams;

internal sealed class StreamChoice : ObservableObject
{
    private static UiStrings Labels => UiStrings.Current;
    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
    private static string Join(params string[] fields) =>
        string.Join(Labels.IsRightToLeft ? "\u200F · \u200F" : " · ", fields.Where(s => s.Length > 0));
    // Keep file sizes and provider codes together inside a right-to-left caption.
    private static string Technical(string value) =>
        Labels.IsRightToLeft && value.Length > 0 ? $"\u200E{value}\u200E" : value;

    public Episode? Episode { get; }
    public StreamOption? Stream { get; }
    public string Name { get; }
    public string Description { get; }
    public Visibility HasDescription => Show(Description.Length > 0);
    public Visibility CanDownload { get; } = Visibility.Collapsed;
    public Visibility StreamingOnly { get; } = Visibility.Collapsed;

    // Only stream rows use the comparison template.
    public StreamMetadata Metadata { get; } = null!;
    public string Resolution => Metadata.Resolution is int height ? $"{height}p" : "—";
    public string Source { get; } = "";
    public string Provider => Join(Metadata.Provider, Metadata.Service);
    public string Language { get; } = "";
    public string Audio => Metadata.Audio switch
    {
        "Mic audio" => Labels[LabelKey.StreamsMicAudio],
        "Brazilian dub" => Labels[LabelKey.StreamsBrazilianDub],
        "Dubbed" => Labels[LabelKey.StreamsDubbed],
        _ => Metadata.Audio
    };
    public string Size => Metadata.SizeBytes == null ? "—" : Metadata.Size;
    public string Peers => Metadata.Peers?.ToString("N0") ?? "—";
    public string ShortTitle => Source == "—" ? Metadata.Resolution != null ? Resolution : Release :
        Join(Metadata.Resolution != null ? Resolution : "", Source);
    public string ShortDetails => Join(Language, Technical(Metadata.Size), ShowProvider == Visibility.Visible ? Provider : "");
    public string Summary => Join(ShortTitle, ShortDetails, Audio, PeerCount);
    private string PeerCount => Metadata.Peers == null ? "" : $"{Peers} {Labels[LabelKey.StreamsPeers]}";
    public string Extra => Join(Metadata.Indexer.Length == 0 ? "" : $"{Labels[LabelKey.StreamsIndexer]} {Technical(Metadata.Indexer)}",
        Audio, Technical(Metadata.Codec), Metadata.Flags.Length == 0 ? "" : $"{Labels[LabelKey.StreamsProviderFlags]} {Technical(Metadata.Flags)}",
        PeerCount);
    public string Release => Metadata.Release.Length > 0 ? Metadata.Release : Labels[LabelKey.StreamsUnspecified];
    public Visibility ShowProvider { get; set; }
    public Visibility ShowAudio => Show(Audio.Length > 0);
    public Visibility ShowPeers => Show(Metadata.Peers.HasValue);
    public Visibility ShowExtra => Show(Extra.Length > 0);
    public Visibility Wide => Show(!IsCompact);
    public Visibility Compact => Show(IsCompact);
    public Visibility Details => Show(Expanded);
    public string Chevron => Expanded ? "\uE70D" : "\uE76C";
    public string DetailAction => Labels[Expanded ? LabelKey.StreamsCollapseDetails : LabelKey.StreamsExpandDetails];

    internal bool IsCompact
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            OnPropertyChanged(nameof(Wide));
            OnPropertyChanged(nameof(Compact));
        }
    }

    internal bool Expanded
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            OnPropertyChanged(nameof(Details));
            OnPropertyChanged(nameof(Chevron));
            OnPropertyChanged(nameof(DetailAction));
        }
    }

    public StreamChoice(Episode episode, string status)
    {
        Episode = episode;
        Name = $"{UiStrings.Current[LabelKey.StreamsEpisodeFallbackTitle]} {episode.Number}";
        Description = episode.Title == Name ? "" : episode.Title;
        if (status.Length > 0) Description = Description.Length == 0 ? status : $"{status}  •  {Description}";
    }

    public StreamChoice(StreamOption stream)
    {
        Stream = stream;
        if (DirectDownload.SupportsStream(stream.Url)) CanDownload = Visibility.Visible;
        else StreamingOnly = Visibility.Visible;
        Name = StreamMetadata.DisplayText(stream.Name);
        Description = StreamMetadata.DisplayText(stream.Description);
        Metadata = StreamMetadata.Parse(stream);
        Language = ContentLanguage.Normalize(Metadata.Language) is { } code
            ? CultureInfo.GetCultureInfo(code).DisplayName : Labels[LabelKey.StreamsUnspecified];
        Source = Metadata.Source.Length > 0 ? Metadata.Source : Name.ReplaceLineEndings(" ").Trim();
        if (Source.Length == 0 || Source == Resolution || Metadata.Source.Length == 0 && Metadata.Service.Length > 0)
            Source = "—";
    }

    public bool Matches(string term) => Contains(Name, term) || Contains(Description, term) ||
        Stream != null && (Contains(Release, term) || Contains(Summary, term) || Contains(Extra, term));

    private static bool Contains(string value, string term) => value.Contains(term, StringComparison.OrdinalIgnoreCase);

    public override string ToString() => Episode == null ? Summary : Name;
}

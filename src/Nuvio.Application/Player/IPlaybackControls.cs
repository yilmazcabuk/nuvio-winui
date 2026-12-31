using Nuvio.Application.Party;
using Nuvio.Application.Player.Controls;
using Nuvio.Domain.Playback;

namespace Nuvio.Application.Player;

public sealed record PlaybackTrack(int Id, string Label, string? Language, bool IsExternal = false, bool IsForced = false)
{
    public bool SupportsSecondLine { get; init; } = true;
    public bool IsDefault { get; init; }
    public TrackRole Role { get; init; }
}

/// <summary>Optional capabilities of a loaded source. Track identifiers are scoped to this player.</summary>
public interface IPlaybackControls : IPartyRatePlayer
{
    string Source { get; }
    IReadOnlyList<PlayerChapter> Chapters { get; }
    IReadOnlyList<PlaybackTrack> AudioTracks { get; }
    IReadOnlyList<PlaybackTrack> SubtitleTracks { get; }
    int? AudioId { get; }
    int? SubtitleId { get; }
    int? SecondarySubtitleId { get; }
    bool SecondarySubtitleFailed => false;
    string? ExternalSubtitlePath { get; }
    string SubtitleText { get; }
    string SecondarySubtitleText { get; }
    TimeSpan AudioDelay { get; }
    TimeSpan SubtitleDelay { get; }
    TimeSpan SecondarySubtitleDelay { get; }
    bool HardwareAvailable { get; }
    bool HardwareEnabled { get; }
    void SetHardware(bool enabled);
    void SetAudioDelay(TimeSpan delay);
    void SetSubtitleDelay(TimeSpan delay, bool secondary = false);
    void SetSubtitleStyle(string fontFamily, double fontSize);
    void SelectAudio(int id);
    void SelectSubtitle(int? id, bool secondary = false);
    void LoadSubtitle(string path, bool secondary = false);
    Task<bool> SelectPrimarySubtitleAsync(int? id, CancellationToken ct);
    Task<bool> LoadPrimarySubtitleAsync(string path, CancellationToken ct);
    void LoadAudio(string path);
}

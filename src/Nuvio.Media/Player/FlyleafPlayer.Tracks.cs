using FlyleafLib;
using FlyleafLib.MediaFramework.MediaPlaylist;
using FlyleafLib.MediaFramework.MediaStream;
using FlyleafLib.Plugins;
using Nuvio.Application.Alignment;
using Nuvio.Application.Player;
using Nuvio.Application.Player.Controls;
using Nuvio.Domain.Alignment;
using Nuvio.Domain.Playback;
using Nuvio.Media.Alignment;
using EnginePlayer = FlyleafLib.MediaPlayer.Player;

namespace Nuvio.Media.Player;

public sealed partial class FlyleafPlayer
{
    private readonly Dictionary<int, string> captions = [];
    private readonly Dictionary<int, ExternalAudioStream> audioFiles = [];
    private string? audioLanguage;
    private bool audioOutput;
    private CancellationTokenSource? secondaryRequest;
    private volatile CaptionIndex? cues;
    private volatile bool secondaryFailed;
    private Task secondaryLoad = Task.CompletedTask;

    public IReadOnlyList<PlayerChapter> Chapters { get; private set; } = [];
    public IReadOnlyList<PlaybackTrack> AudioTracks { get; private set; } = [];
    public IReadOnlyList<PlaybackTrack> SubtitleTracks { get; private set; } = [];
    public int? AudioId { get; private set; }
    public int? SubtitleId { get; private set; }
    public int? SecondarySubtitleId { get; private set; }
    public bool SecondarySubtitleFailed => secondaryFailed;
    public string? ExternalSubtitlePath { get; private set; }
    public TimeSpan AudioDelay { get; private set; }
    public TimeSpan SubtitleDelay { get; private set; }
    public TimeSpan SecondarySubtitleDelay { get; private set; }
    public double Rate { get; private set; } = 1;
    public bool HardwareAvailable { get; private set; }
    public bool HardwareEnabled { get; private set; }

    public string SubtitleText
    {
        get
        {
            lock (gate)
                return ready && engine?.Subtitles.SubsRenderer?.Mode == SubtitlesRenderMode.Text
                    ? engine.Subtitles.SubsText ?? "" : "";
        }
    }

    public string SecondarySubtitleText =>
        cues?.TextAt((long)(Snapshot.Position - SecondarySubtitleDelay).TotalMilliseconds) ?? "";

    private static string? Tag(StreamBase stream) =>
        stream.Metadata.GetValueOrDefault("language") ?? stream.Language?.Culture?.ThreeLetterISOLanguageName;

    private static unsafe PlaybackTrack Describe(StreamBase stream)
    {
        var disposition = (int)stream.AVStream->disposition;
        // FFmpeg AV_DISPOSITION_COMMENT, VISUAL_IMPAIRED and HEARING_IMPAIRED.
        var role = (disposition & 0x08) != 0 ? TrackRole.Commentary :
            (disposition & 0x100) != 0 ? TrackRole.AudioDescription :
            (disposition & 0x80) != 0 ? TrackRole.HearingImpaired : TrackRole.Standard;
        return new(stream.StreamIndex, stream.Title ?? stream.Language?.TopEnglishName ?? $"Track {stream.StreamIndex + 1}",
            Tag(stream)) { IsDefault = DefaultTrack(stream), Role = TrackPreference.RoleOf(stream.Title, role) };
    }

    private static unsafe bool DefaultTrack(StreamBase stream) => ((int)stream.AVStream->disposition & 1) != 0;

    private static unsafe bool Forced(StreamBase stream) => ((int)stream.AVStream->disposition & 64) != 0;

    private unsafe void PrepareTracks(EnginePlayer player, TrackLanguages? preferences)
    {
        Chapters = player.Chapters?.Select((chapter, i) => new PlayerChapter(TimeSpan.FromTicks(chapter.StartTime),
            string.IsNullOrWhiteSpace(chapter.Title) ? $"Chapter {i + 1}" : chapter.Title)).ToArray() ?? [];
        HardwareAvailable = player.Video.HWAcceleration;
        HardwareEnabled = player.Video.HWAcceleration;
        AudioTracks = player.Audio.Streams.Select(Describe).ToArray();
        var local = LocalAlignmentMedia.IsLocal(Source);
        SubtitleTracks = player.Subtitles.Streams.Select(t => Describe(t) with
        {
            IsForced = Forced(t),
            SupportsSecondLine = local && MediaReader.IsTextSubtitle(t.AVStream)
        }).ToArray();
        FindSidecars();
        var preferred = settings?.PreferredAudio(AudioTracks) ??
            EditPlaybackPreferences.AutomaticAudio(preferences, deviceLanguage, AudioTracks);
        if (audioOutput && preferred is { } selected && selected != player.Audio.StreamIndex)
            player.Open(player.Audio.Streams.First(t => t.StreamIndex == selected), resync: false);
        // Keep the selected language for subtitles and preferences even on a silent endpoint.
        AudioId = audioOutput ? player.Audio.Stream?.StreamIndex : preferred ??
            player.Audio.Streams.FirstOrDefault(DefaultTrack)?.StreamIndex ?? player.Audio.Streams.FirstOrDefault()?.StreamIndex;
        audioLanguage = AudioTracks.FirstOrDefault(t => t.Id == AudioId)?.Language;
        if (settings != null)
        {
            if (settings.Brightness is { } level) ApplyBrightness(player, level);
            AudioDelay = settings.AudioDelay(AudioEndpoint(player));
            if (AudioDelay != TimeSpan.Zero) player.Audio.Delay = AudioDelay.Ticks;
            SubtitleDelay = settings.SubtitleDelay(false);
            SecondarySubtitleDelay = settings.SubtitleDelay(true);
            if (settings.PreferredSubtitle(SubtitleTracks, out var secondary, true) && secondary.HasValue)
                OpenCaption(player, secondary, true);
            if (settings.PreferredSubtitle(SubtitleTracks, out var primary))
            {
                if (primary.HasValue) OpenCaption(player, primary);
                return;
            }
        }
        if (preferences == null) return;
        var choices = SubtitleTracks.Where(t => TrackPreference.RoleOf(t.Label, t.Role) != TrackRole.Commentary)
            .OrderByDescending(t => t.IsDefault)
            .Select(t => new SubtitleTrack(t.Id, t.Language, t.Label, t.IsForced)).ToArray();
        if (SubtitleSelection.Choose(preferences, deviceLanguage, audioLanguage, choices) is { } id)
            OpenCaption(player, (int)id);
    }

    private void FindSidecars()
    {
        if (!Path.IsPathFullyQualified(Source) || Path.GetDirectoryName(Source) is not { } folder) return;
        var prefix = Path.GetFileNameWithoutExtension(Source);
        try
        {
            foreach (var path in Directory.EnumerateFiles(folder, prefix + ".*").Take(128))
                if (Path.GetExtension(path).ToLowerInvariant() is ".srt" or ".ass" or ".ssa" or ".vtt")
                    RegisterCaption(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private int RegisterCaption(string path)
    {
        foreach (var item in captions)
            if (string.Equals(path, item.Value, StringComparison.OrdinalIgnoreCase)) return item.Key;
        int id = -1 - captions.Count;
        var name = Path.GetFileNameWithoutExtension(path);
        var tag = name.Split('.').Skip(1).Select(ContentLanguage.Normalize).FirstOrDefault(t => t != null);
        captions[id] = path;
        SubtitleTracks = [.. SubtitleTracks, new(id, name, tag, true) { SupportsSecondLine = LocalAlignmentMedia.IsLocal(path) }];
        return id;
    }

    public void SelectAudio(int id) => Post(p =>
    {
        if (AudioTracks.FirstOrDefault(t => t.Id == id) is not { } selected) return;
        if (audioOutput)
        {
            if (audioFiles.TryGetValue(id, out var file))
            {
                if (!p.Open(file).Success) return;
            }
            else if (p.Audio.Streams.FirstOrDefault(t => t.StreamIndex == id) is not { } track || !p.Open(track).Success) return;
        }
        AudioId = id;
        audioLanguage = selected.Language;
        settings?.AudioSelected(selected);
        if (audioOutput) p.Audio.Delay = AudioDelay.Ticks;
    });

    public void LoadAudio(string path) => Post(p =>
    {
        if (!audioOutput || !File.Exists(path)) return;
        var audio = new ExternalAudioStream { Url = path, Language = Language.Unknown };
        PlaylistItem.AddExternalStream(audio, p.Playlist.Selected, "OpenDefault");
        int id = -1 - audioFiles.Count;
        audioFiles.Add(id, audio);
        AudioTracks = [.. AudioTracks, new(id, Path.GetFileName(path), null, true)];
        SelectAudio(id);
    });

    public void LoadSubtitle(string path, bool secondary = false) => Post(p =>
    {
        if (File.Exists(path)) OpenCaption(p, RegisterCaption(path), secondary, remember: true);
        else if (secondary)
        {
            secondaryRequest?.Cancel();
            secondaryFailed = true;
        }
    });

    public void SelectSubtitle(int? id, bool secondary = false) => Post(p => OpenCaption(p, id, secondary, remember: true));

    public Task<bool> SelectPrimarySubtitleAsync(int? id, CancellationToken ct) =>
        ApplyPrimaryAsync(player => OpenPrimary(player, id, remember: true), ct);

    public Task<bool> LoadPrimarySubtitleAsync(string path, CancellationToken ct) =>
        ApplyPrimaryAsync(player => File.Exists(path) && OpenPrimary(player, RegisterCaption(path), remember: true), ct);

    private async Task<bool> ApplyPrimaryAsync(Func<EnginePlayer, bool> apply, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!commands.Writer.TryWrite(player =>
        {
            if (ct.IsCancellationRequested) { result.TrySetCanceled(ct); return; }
            try { result.TrySetResult(apply(player)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException
                or ArgumentException or NotSupportedException)
            {
                result.TrySetResult(false);
            }
        })) return false;
        // Startup failure or closing can stop the worker before it consumes the command.
        var done = await Task.WhenAny(result.Task, worker).WaitAsync(ct).ConfigureAwait(false);
        return done == result.Task && await result.Task.ConfigureAwait(false);
    }

    private void OpenCaption(EnginePlayer player, int? id, bool secondary = false, bool remember = false)
    {
        if (!secondary)
        {
            OpenPrimary(player, id, remember);
            return;
        }

        var selectedTrack = SubtitleTracks.FirstOrDefault(t => t.Id == id);
        if (id != null && selectedTrack == null) return;
        secondaryRequest?.Cancel();
        secondaryRequest?.Dispose();
        secondaryRequest = null;
        secondaryFailed = false;
        if (id == null)
        {
            lock (gate)
            {
                cues = null;
                SecondarySubtitleId = null;
            }
            if (remember) settings?.SubtitleSelected(null, true);
        }
        else if (selectedTrack?.SupportsSecondLine == true)
        {
            // Keep the old track selected and visible while its replacement is being decoded.
            var path = captions.GetValueOrDefault(id.Value);
            secondaryRequest = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            secondaryLoad = LoadSecondaryAsync(secondaryLoad, path ?? Source, id.Value, path != null, secondaryRequest.Token, remember);
        }
        else secondaryFailed = remember;
    }

    private bool OpenPrimary(EnginePlayer player, int? id, bool remember)
    {
        var selectedTrack = SubtitleTracks.FirstOrDefault(t => t.Id == id);
        if (id != null && selectedTrack == null) return false;
        if (id is int key && captions.TryGetValue(key, out var sidecar) && !File.Exists(sidecar)) return false;

        if (!TryOpenPrimary(player, id))
        {
            // Flyleaf can close the previous decoder before rejecting a replacement.
            // Reopen it, or reflect Off if it is no longer available. Keep the saved preference.
            if (SubtitleId is int previous && !TryOpenPrimary(player, previous))
                TryOpenPrimary(player, null);
            return false;
        }
        if (remember) settings?.SubtitleSelected(selectedTrack, false);
        return true;
    }

    private bool TryOpenPrimary(EnginePlayer player, int? id)
    {
        // WinUI can move plain text above transport controls. Preserve authored ASS positions on the video.
        if (textCaptions && id is int selected && player.Config.Plugins.TryGetValue("LibAss", out var options))
        {
            var styled = captions.TryGetValue(selected, out var file)
                ? Path.GetExtension(file).ToLowerInvariant() is ".ass" or ".ssa"
                : player.Subtitles.Streams.FirstOrDefault(s => s.StreamIndex == selected)?.Codec is "ass" or "ssa";
            options["Enabled"] = styled.ToString();
        }

        string? external = null;
        if (id == null) player.Subtitles.Enabled = false;
        else if (captions.TryGetValue(id.Value, out external))
        {
            if (!player.Open(external, forceSubtitles: true).Success) return false;
        }
        else if (player.Subtitles.Streams.FirstOrDefault(t => t.StreamIndex == id) is not { } track ||
            !player.Open(track).Success) return false;
        SubtitleId = id;
        ExternalSubtitlePath = external;
        if (id.HasValue) player.Subtitles.Delay = SubtitleDelay.Ticks;
        return true;
    }

    private async Task LoadSecondaryAsync(Task previous, string path, int id, bool external, CancellationToken ct, bool remember)
    {
        try
        {
            await previous.ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var items = await AlignmentServices.ReadCuesAsync(path, external ? null : id, ct).ConfigureAwait(false);
            if (items.Count == 0) throw new AlignmentException("No text cues found.");
            var sorted = new CaptionIndex(items);
            lock (gate)
            {
                if (closing || ct.IsCancellationRequested) return;
                cues = sorted;
                SecondarySubtitleId = id;
            }
            if (remember) Post(_ =>
            {
                if (!ct.IsCancellationRequested) settings?.SubtitleSelected(SubtitleTracks.First(t => t.Id == id), true);
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or AlignmentException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            lock (gate)
                if (!closing && !ct.IsCancellationRequested) secondaryFailed = true;
        }
    }

    private static string? AudioEndpoint(EnginePlayer p) =>
        p.Audio.Device == Engine.Audio.DefaultDevice ? Engine.Audio.CurrentDevice?.Id : p.Audio.Device?.Id;

    public void SetAudioDelay(TimeSpan delay) => Post(p =>
    {
        p.Audio.Delay = (AudioDelay = delay).Ticks;
        settings?.SaveAudioDelay(AudioEndpoint(p), delay);
    });

    public void SetSubtitleDelay(TimeSpan delay, bool secondary = false) => Post(p =>
    {
        if (secondary) SecondarySubtitleDelay = delay;
        else p.Subtitles.Delay = (SubtitleDelay = delay).Ticks;
        settings?.SaveSubtitleDelay(secondary, delay);
    });

    public void SetSubtitleStyle(string fontFamily, double fontSize)
    {
        if (string.IsNullOrWhiteSpace(fontFamily) || !double.IsFinite(fontSize)) return;
        Post(p => p.Subtitles.RenderStyle = p.Subtitles.RenderStyle with
        {
            FontFamily = fontFamily, FontSize = Math.Clamp(fontSize, 12, 160)
        });
    }

    public void SetRate(double rate)
    {
        if (double.IsFinite(rate)) Post(p => p.Speed = Rate = Math.Clamp(rate, 0.2, 4.2));
    }

    public void SetHardware(bool enabled) => Post(p =>
    {
        if (!HardwareAvailable || p.Video.Stream is not { } video || p.Video.HWAcceleration == enabled) return;
        p.Config.Video.HWAcceleration = enabled;
        p.Open(video, defaultAudio: false);
        HardwareEnabled = p.Video.HWAcceleration;
    });
}

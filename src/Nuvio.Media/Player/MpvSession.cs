using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Nuvio.Application.Player;
using Nuvio.Domain.Playback;
using static Nuvio.Media.Player.MpvNative;

namespace Nuvio.Media.Player;

/// <summary>All native operations, including teardown, run on the render worker.</summary>
internal sealed unsafe class MpvSession : IDisposable
{
    private enum Observed : ulong { Position = 1, Duration, Paused, Ended, Volume, AudioLanguage }
    private nint _client;
    private nint _renderer;
    private GCHandle _signal;
    private TrackLanguages? _languages;

    internal void Open(string source, PlaybackSnapshot initial, AutoResetEvent wake, TrackLanguages? languages)
    {
        _client = Create();
        if (_client == 0) throw new InvalidOperationException("libmpv could not create a player.");

        Configure("vo", "libmpv");
        Configure("hwdec", "auto-copy");
        Configure("keep-open", "yes");
        Configure("ytdl", "no");
        Configure("osc", "no");
        Configure("input-default-bindings", "no");
        Configure("volume-max", "150");
        Configure("volume", initial.Volume.ToString(CultureInfo.InvariantCulture));
        Configure("pause", initial.IsPaused ? "yes" : "no");
        if (languages != null) ConfigureTracks(languages);
        if (initial.Position > TimeSpan.Zero)
            Configure("start", Seconds(initial.Position));
        Check(Initialize(_client));

        fixed (byte* sw = "sw\0"u8)
        {
            RenderParameter* options = stackalloc RenderParameter[] { new(Parameter.Api, sw), default };
            Check(CreateRenderer(out _renderer, _client, options));
        }

        // Both callbacks run on mpv threads. Only wake this worker there, never call back into mpv.
        _signal = GCHandle.Alloc(wake);
        SetWakeup(_client, &Wake, GCHandle.ToIntPtr(_signal));
        SetUpdate(_renderer, &Wake, GCHandle.ToIntPtr(_signal));
        Watch(Observed.Position, "time-pos", Format.Double);
        Watch(Observed.Duration, "duration", Format.Double);
        Watch(Observed.Paused, "pause", Format.Flag);
        Watch(Observed.Ended, "eof-reached", Format.Flag);
        Watch(Observed.Volume, "volume", Format.Double);
        Watch(Observed.AudioLanguage, "current-tracks/audio/lang", Format.String);
        Command("loadfile\0"u8, source);
    }

    [UnmanagedCallersOnly]
    private static void Wake(nint context) => ((AutoResetEvent)GCHandle.FromIntPtr(context).Target!).Set();

    private void Configure(string key, string value) => Check(Option(_client, key, value));

    private void ConfigureTracks(TrackLanguages languages)
    {
        var device = CultureInfo.CurrentUICulture.Name;
        if (languages.AudioTargets(device) is { Count: > 0 } audio)
            Configure("alang", LanguageList(audio));
        // Wait for the actual audio choice before enabling captions. A forced track can be
        // absent or have the same language tag as a full translation.
        Configure("sid", "no");
        _languages = languages;
    }

    private string? ReadString(string key)
    {
        var value = GetString(_client, key);
        if (value == 0) return null;
        try { return Marshal.PtrToStringUTF8(value); }
        finally { Free(value); }
    }

    private void SelectCaptions()
    {
        if (_languages == null || !int.TryParse(ReadString("track-list/count"), CultureInfo.InvariantCulture,
                out var count) || count is < 1 or > 512) return;
        var tracks = new List<SubtitleTrack>();
        for (var index = 0; index < count; index++)
        {
            var prefix = FormattableString.Invariant($"track-list/{index}/");
            if (ReadString(prefix + "type") != "sub" ||
                !long.TryParse(ReadString(prefix + "id"), CultureInfo.InvariantCulture, out var id)) continue;
            tracks.Add(new(id, ReadString(prefix + "lang"), ReadString(prefix + "title"),
                ReadString(prefix + "forced") == "yes"));
        }
        if (tracks.Count == 0) return;
        var selected = SubtitleSelection.Choose(_languages, CultureInfo.CurrentUICulture.Name,
            ReadString("current-tracks/audio/lang"), tracks);
        if (selected is { } sid) Check(SetAsync(_client, 0, "sid", Format.Int64, &sid));
    }

    private static string LanguageList(IReadOnlyList<string> targets)
    {
        var tags = new List<string>(targets.Count * 2);
        foreach (var tag in targets)
        {
            tags.Add(tag);
            var region = tag.IndexOf('-');
            if (region > 0) tags.Add(tag[..region]);
        }
        return string.Join(',', tags.Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private void Watch(Observed id, string key, Format format) => Check(Observe(_client, (ulong)id, key, format));

    private static string Seconds(TimeSpan time) => time.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture);

    private void Command(ReadOnlySpan<byte> name, string argument, ReadOnlySpan<byte> mode = default)
    {
        // The native command API copies a null-terminated argv. Keep the source a single literal
        // argument, including paths with quotes, spaces, punctuation or non-ASCII characters.
        fixed (byte* command = name, value = Encoding.UTF8.GetBytes(argument + '\0'), option = mode)
        {
            byte** args = stackalloc byte*[] { command, value, option, null };
            Check(CommandAsync(_client, 0, args));
        }
    }

    internal void Seek(TimeSpan position) => Command("seek\0"u8, Seconds(position), "absolute+exact\0"u8);

    internal void SetPaused(bool paused)
    {
        int value = paused ? 1 : 0;
        Check(SetAsync(_client, 0, "pause", Format.Flag, &value));
    }

    internal void SetVolume(double volume) => Check(SetAsync(_client, 0, "volume", Format.Double, &volume));
    internal void SetRate(double rate) => Check(SetAsync(_client, 0, "speed", Format.Double, &rate));

    internal PlaybackSnapshot ReadEvents(PlaybackSnapshot snapshot)
    {
        // Event data is borrowed and expires at the next call to mpv_wait_event.
        while (true)
        {
            var message = WaitEvent(_client, 0);
            Check(message->Error);
            switch (message->Id)
            {
                case EventId.None:
                    return snapshot;
                case EventId.Shutdown:
                    throw new InvalidOperationException("The player stopped unexpectedly.");
                case EventId.FileLoaded:
                    SelectCaptions();
                    snapshot = snapshot with { IsReady = true };
                    break;
                case EventId.EndFile:
                    var end = (EndFile*)message->Data;
                    if (end->Reason == 4) Check(end->Error);
                    snapshot = snapshot with { IsEnded = true, IsPaused = true };
                    break;
                case EventId.PropertyChange:
                    var property = (Property*)message->Data;
                    if ((Observed)message->UserData == Observed.AudioLanguage)
                    {
                        // A missing property also clears the old tag when a track disappears.
                        var tag = property->Format == Format.String && property->Data != null
                            ? Marshal.PtrToStringUTF8(*(nint*)property->Data) : null;
                        snapshot = snapshot with { AudioLanguage = tag };
                        break;
                    }
                    if (property->Data == null) break;
                    snapshot = (Observed)message->UserData switch
                    {
                        Observed.Position => snapshot with { Position = ReadTime(property) },
                        Observed.Duration => snapshot with { Duration = ReadTime(property) },
                        Observed.Paused => snapshot with { IsPaused = *(int*)property->Data != 0 },
                        Observed.Ended => snapshot with { IsEnded = *(int*)property->Data != 0 },
                        Observed.Volume => snapshot with { Volume = *(double*)property->Data },
                        _ => snapshot
                    };
                    break;
            }
        }
    }

    private static TimeSpan ReadTime(Property* value) => TimeSpan.FromSeconds(Math.Max(0, *(double*)value->Data));

    internal bool RenderFrame(byte[] buffer, int width, int height)
    {
        if ((Update(_renderer) & 1) == 0) return false;
        int* size = stackalloc int[] { width, height };
        nuint stride = (nuint)width * 4;
        fixed (byte* pixels = buffer, format = "bgr0\0"u8)
        {
            RenderParameter* options = stackalloc RenderParameter[]
            {
                new(Parameter.Size, size),
                new(Parameter.Format, format),
                new(Parameter.Stride, &stride),
                new(Parameter.Pixels, pixels),
                default
            };
            Check(Render(_renderer, options));
        }
        return true;
    }

    private static void Check(int status)
    {
        if (status < 0)
            throw new InvalidOperationException($"libmpv: {Marshal.PtrToStringUTF8(ErrorString(status))}.");
    }

    public void Dispose()
    {
        if (_renderer != 0)
        {
            SetUpdate(_renderer, null, 0);
            FreeRenderer(_renderer);
            _renderer = 0;
        }
        if (_client != 0)
        {
            SetWakeup(_client, null, 0);
            TerminateDestroy(_client);
            _client = 0;
        }
        if (_signal.IsAllocated) _signal.Free();
    }
}

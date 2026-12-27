using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Nuvio.Application.Player;
using Nuvio.Domain.Playback;
using Nuvio.Windows.Accounts;

namespace Nuvio.Windows.Playback;

/// <summary>A single protected snapshot scoped to the current Windows user and profile.
/// Unreadable profiles keep transient edits in memory without replacing the original data.</summary>
public sealed class DpapiPlaybackPreferenceStore : IPlaybackPreferenceStore
{
    private const int MaxKeys = 512;
    private const int MaxSize = 4 * 1024 * 1024;
    private readonly Lock gate = new();
    private readonly string path;
    private readonly byte[] purpose;
    private Snapshot? snapshot;
    private bool readOnly;

    public DpapiPlaybackPreferenceStore(string directory)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        path = Path.Combine(root, "playback-preferences-v1.dat");
        purpose = SHA256.HashData(Encoding.UTF8.GetBytes("Nuvio.WinUI/playback-preferences/v1/" + root));
    }

    private sealed record Snapshot(Dictionary<string, PlayerTrackPreferences> Tracks,
        Dictionary<string, int> Audio, Dictionary<string, int> Primary, Dictionary<string, int> Secondary,
        float? Brightness)
    {
        public Dictionary<string, int> Delays(PlaybackDelay scope) => scope switch
        {
            PlaybackDelay.AudioOutput => Audio,
            PlaybackDelay.PrimarySubtitle => Primary,
            PlaybackDelay.SecondarySubtitle => Secondary,
            _ => throw new ArgumentOutOfRangeException(nameof(scope))
        };
    }

    // Local video identifiers may be absolute paths. Keep only opaque, ordinal lookup keys.
    private static string Key(string id) => Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(id.AsSpan())));

    private Snapshot Current => snapshot ??= Read() ?? new([], [], [], [], null);

    public PlayerTrackPreferences? LoadTracks(string contentId)
    {
        lock (gate) return Current.Tracks.GetValueOrDefault(Key(contentId));
    }

    public void SaveTracks(string contentId, PlayerTrackPreferences preferences)
    {
        lock (gate) Put(Current.Tracks, Key(contentId), preferences);
    }

    public int? LoadDelay(PlaybackDelay scope, string key)
    {
        lock (gate) return Current.Delays(scope).TryGetValue(Key(key), out int delay) ? delay : null;
    }

    public void SaveDelay(PlaybackDelay scope, string key, int delayMs)
    {
        lock (gate) Put(Current.Delays(scope), Key(key), delayMs);
    }

    public float? LoadBrightness()
    {
        lock (gate) return Current.Brightness;
    }

    public void SaveBrightness(float level)
    {
        lock (gate)
        {
            snapshot = Current with { Brightness = level };
            Write();
        }
    }

    private void Put<T>(Dictionary<string, T> items, string key, T value)
    {
        if (items.Count >= MaxKeys && !items.ContainsKey(key))
        {
            var recent = items.Skip(MaxKeys / 8).ToArray();
            items.Clear();
            foreach (var entry in recent) items.Add(entry.Key, entry.Value);
        }
        items[key] = value;
        Write();
    }

    private Snapshot? Read()
    {
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length is <= 0 or > MaxSize || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException();
            var ciphertext = new byte[(int)file.Length];
            file.ReadExactly(ciphertext);
            var bytes = DpapiProtector.Transform(ciphertext, purpose, protect: false);
            try
            {
                return JsonSerializer.Deserialize<Snapshot>(bytes) is
                    { Tracks.Count: <= MaxKeys, Audio.Count: <= MaxKeys, Primary.Count: <= MaxKeys, Secondary.Count: <= MaxKeys } saved
                    ? saved : throw new InvalidDataException();
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or
            InvalidDataException or CryptographicException)
        {
            readOnly = true;
            return null;
        }
    }

    private void Write()
    {
        if (readOnly) return;
        var pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(Current);
            byte[] ciphertext;
            try { ciphertext = DpapiProtector.Transform(bytes, purpose, protect: true); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
            if (ciphertext.Length > MaxSize) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var file = File.Open(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(ciphertext);
                file.Flush(flushToDisk: true);
            }
            File.Move(pending, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or
            CryptographicException) { /* Retain the applied preference in memory. */ }
        finally
        {
            try { File.Delete(pending); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}

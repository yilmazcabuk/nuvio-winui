using System.Globalization;
using System.Text;
using Nuvio.Application.Alignment;
using Nuvio.Domain.Alignment;
using Nuvio.Media.Player;

namespace Nuvio.Media.Alignment;

public static class AlignmentServices
{
    public static Task<IReadOnlyList<TimedCue>> ReadCuesAsync(string path, int? streamIndex, CancellationToken ct = default) =>
        Task.Run<IReadOnlyList<TimedCue>>(() =>
        {
            var file = LocalAlignmentMedia.Local(path);
            if (streamIndex == null && new FileInfo(file).Length > 8 * 1024 * 1024)
                throw new AlignmentException("Choose a subtitle file smaller than 8 MB.");
            FlyleafRuntime.EnsureStarted();
            using var input = new MediaReader(file);
            if (input.TextTracks.Count == 0) return [];
            var index = streamIndex ?? input.TextTracks[0];
            return input.ReadCaptions([index], streamIndex == null, ct).GetValueOrDefault(index) ?? [];
        }, ct);

    public static SubtitleAlignment Create(string directory)
    {
        var root = Path.Combine(Path.GetFullPath(directory), "alignment");
        return new(new LocalAlignmentMedia(root), new LocalSpeechModel(root));
    }
}

/// <summary>Read selected local streams independently of the player. Never seek the playing decoder.</summary>
public sealed class LocalAlignmentMedia(string directory) : IAlignmentMedia
{
    private readonly string root = Path.GetFullPath(directory);
    private readonly Lock files = new();
    private readonly List<string> generated = [];
    private int generation;

    public Task<CueSample> CaptionsAsync(AlignmentSelection selection, bool includeReferences, CancellationToken ct) => Task.Run(() =>
    {
        var file = Local(selection.Source);
        var external = selection.ExternalSubtitle == null ? null : Local(selection.ExternalSubtitle);
        FlyleafRuntime.EnsureStarted();
        using var video = includeReferences || external == null ? new MediaReader(file) : null;
        int? selected = external != null ? null : selection.SubtitleId;
        var references = includeReferences ? video!.TextTracks.Where(id => id != selected &&
            (selection.ReferenceId == null || selection.ReferenceId == id)).Take(4).ToArray() : [];
        var requested = selected is int id ? references.Append(id).ToArray() : references;
        var tracks = video?.ReadCaptions(requested, false, ct) ?? [];
        IReadOnlyList<TimedCue> cues;
        if (external != null)
        {
            if (new FileInfo(external).Length > 8 * 1024 * 1024)
                throw new AlignmentException("Choose a subtitle file smaller than 8 MB.");
            using var captions = new MediaReader(external);
            if (captions.TextTracks.Count == 0) throw Missing();
            var index = captions.TextTracks[0];
            cues = captions.ReadCaptions([index], true, ct)[index];
        }
        else if (selected != null && tracks.TryGetValue(selected.Value, out var found)) cues = found;
        else throw Missing();
        if (cues.Count == 0) throw Missing();
        return new CueSample(cues, references.Select(index => tracks[index]).Where(list => list.Count > 0).ToArray());
    }, ct);

    public Task<AudioSample> AudioAsync(AlignmentSelection selection, CancellationToken ct) => Task.Run(() =>
    {
        var file = Local(selection.Source);
        if (selection.AudioId == null) throw new AlignmentException("Select an embedded audio track.");
        FlyleafRuntime.EnsureStarted();
        using var video = new MediaReader(file);
        return video.ReadAudio(selection.AudioId.Value, Math.Max(0, selection.PositionMs - 60_000), ct);
    }, ct);

    private static AlignmentException Missing() => new("Choose a text subtitle. Image subtitles cannot be aligned.");

    internal static bool IsLocal(string path) => Path.IsPathFullyQualified(path) &&
        !path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith("//", StringComparison.Ordinal);

    internal static string Local(string path)
    {
        if (!IsLocal(path) || !File.Exists(path))
            throw new AlignmentException("Automatic timing requires a local video and local subtitles.");
        return Path.GetFullPath(path);
    }

    public Task<string> SaveAsync(IReadOnlyList<TimedCue> cues, CancellationToken ct)
    {
        int version = Volatile.Read(ref generation);
        return Task.Run(() =>
        {
            if (Directory.CreateDirectory(root).Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
            var path = Path.Combine(root, $"{Guid.NewGuid():N}.srt");
            try
            {
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    int index = 0;
                    foreach (var cue in cues)
                    {
                        ct.ThrowIfCancellationRequested();
                        writer.WriteLine((++index).ToString(CultureInfo.InvariantCulture));
                        writer.WriteLine($"{Timestamp(cue.StartMs)} --> {Timestamp(cue.EndMs)}");
                        writer.WriteLine(cue.Text);
                        writer.WriteLine();
                    }
                }
                lock (files)
                {
                    ct.ThrowIfCancellationRequested();
                    if (generation != version) throw new OperationCanceledException();
                    generated.Add(path);
                }
                return path;
            }
            catch { Delete(path); throw; }
        }, ct);
    }

    private static string Timestamp(long ms) => FormattableString.Invariant(
        $"{ms / 3600000:D2}:{ms / 60000 % 60:D2}:{ms / 1000 % 60:D2},{ms % 1000:D3}");

    public void ReleaseFiles()
    {
        lock (files)
        {
            Interlocked.Increment(ref generation);
            foreach (var path in generated) Delete(path);
            generated.Clear();
        }
    }

    private static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}

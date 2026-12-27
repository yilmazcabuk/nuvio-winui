using System.Security.Cryptography;
using Nuvio.Application.Alignment;

namespace Nuvio.Media.Alignment;

/// <summary>Opt-in, profile-local activation of pinned Silero weights without a network request.</summary>
public sealed class LocalSpeechModel(string directory) : ISpeechModel
{
    private const string Digest = "5ABFFEDB754E797B5DE6E1613FF92EEA0D1077AB76E549EF3FEA1DB5E8CEADF7";
    private const int Size = 487238;
    private readonly string path = Path.Combine(Path.GetFullPath(directory), "silero-v5-16k.bin");
    private readonly SemaphoreSlim writer = new(1);

    private void CheckDirectory()
    {
        var parent = new DirectoryInfo(Path.GetDirectoryName(path)!);
        if (parent.Exists && parent.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
    }

    private byte[]? ReadVerified(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        CheckDirectory();
        var file = new FileInfo(path);
        if (!file.Exists || file.Length != Size || file.LinkTarget != null) return null;
        var bytes = new byte[Size];
        using var stream = File.OpenRead(path);
        stream.ReadExactly(bytes);
        ct.ThrowIfCancellationRequested();
        return Verify(bytes) ? bytes : null;
    }

    private static bool Verify(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)) == Digest;

    public Task<bool> InstalledAsync(CancellationToken ct = default) => Task.Run(() => ReadVerified(ct) != null, ct);

    public async Task InstallAsync(IProgress<int>? progress = null, CancellationToken ct = default)
    {
        await writer.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (await InstalledAsync(ct).ConfigureAwait(false)) { progress?.Report(100); return; }
            await Task.Run(() =>
            {
                using var resource = typeof(LocalSpeechModel).Assembly.GetManifestResourceStream("Nuvio.Silero16k");
                if (resource?.Length != Size) throw new AlignmentException("The bundled speech model is unavailable.");
                var bytes = new byte[Size];
                resource.ReadExactly(bytes);
                if (!Verify(bytes)) throw new AlignmentException("Speech model verification failed.");
                var root = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (root.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
                var temp = Path.Combine(root.FullName, $"{Guid.NewGuid():N}.tmp");
                try
                {
                    using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        for (int i = 0; i < bytes.Length; i += 32 * 1024)
                        {
                            ct.ThrowIfCancellationRequested();
                            output.Write(bytes, i, Math.Min(32 * 1024, bytes.Length - i));
                            progress?.Report((int)(99 * output.Position / Size));
                        }
                        output.Flush(true);
                    }
                    ct.ThrowIfCancellationRequested();
                    File.Move(temp, path, true);
                    progress?.Report(100);
                }
                finally { File.Delete(temp); }
            }, ct).ConfigureAwait(false);
        }
        finally { writer.Release(); }
    }

    public async Task RemoveAsync(CancellationToken ct = default)
    {
        await writer.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                CheckDirectory();
                File.Delete(path);
            }, ct).ConfigureAwait(false);
        }
        finally { writer.Release(); }
    }

    public Task<IReadOnlyList<long>> DetectStartsAsync(AudioSample sample, CancellationToken ct = default) => Task.Run(() =>
    {
        var bytes = ReadVerified(ct) ?? throw new AlignmentException("Install the speech model to analyze local audio.");
        return new SileroDetector(bytes).Detect(sample.Samples, sample.StartMs, ct);
    }, ct);
}

using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Nuvio.Application.Streams;
using Nuvio.Domain.Playback;

namespace Nuvio.Infrastructure.Streams;

/// <summary>Owns the local text tracks for one player. The shared transport belongs to the profile.</summary>
public sealed class AddonSubtitleFiles(string directory, HttpClient client) : IAddonSubtitleFiles
{
    private const int MaxBytes = 2 * 1024 * 1024;
    private readonly string folder = Path.Combine(Path.GetFullPath(directory), $"subtitles-{Guid.NewGuid():N}");
    private readonly Dictionary<string, string> files = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim writer = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private Task? closing;

    public async Task<string> DownloadAsync(AddonSubtitle subtitle, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!AddonStreamProvider.TryGetDirectUrl(subtitle.Url, out var url)) throw Unavailable();
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(20));
            var token = deadline.Token;
            await writer.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (files.TryGetValue(url, out var existing)) return existing;
                var data = await ReadAsync(new Uri(url), token).ConfigureAwait(false);
                var extension = Format(data);
                token.ThrowIfCancellationRequested();
                // Flyleaf uses the dotted language tag in the filename. Never use a provider label as a path.
                var language = ContentLanguage.Normalize(subtitle.Language) ?? "und";
                if (Directory.CreateDirectory(folder).Attributes.HasFlag(FileAttributes.ReparsePoint)) throw Unavailable();
                var path = Path.Combine(folder, $"Subtitles {files.Count + 1}.{language}.{extension}");
                var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true);
                try
                {
                    await using (output)
                        await output.WriteAsync(data, token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    files.Add(url, path);
                    return path;
                }
                catch { Delete(path); throw; }
            }
            finally { writer.Release(); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested || lifetime.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct.IsCancellationRequested ? ct : new CancellationToken(true));
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException
            or OperationCanceledException or InvalidOperationException or ArgumentException or FormatException or NotSupportedException)
        {
            // Transport and file exceptions can contain private URLs, credentials or profile paths.
            throw Unavailable();
        }
    }

    private async Task<byte[]> ReadAsync(Uri address, CancellationToken ct)
    {
        for (int redirects = 0; ; redirects++)
        {
            using var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                if (redirects >= 2 || response.Headers.Location is not { } location ||
                    !Uri.TryCreate(address, location, out var next) || !AllowedRedirect(address, next))
                    throw Unavailable();
                address = next;
                continue;
            }
            if (!response.IsSuccessStatusCode) throw Unavailable();
            var data = await BoundedAsync(response.Content, ct).ConfigureAwait(false);
            // Some subtitle endpoints return a gzip file without a Content-Encoding header.
            if (data is not [0x1f, 0x8b, ..]) return data;
            using var expanded = new StreamContent(new GZipStream(new MemoryStream(data), CompressionMode.Decompress));
            return await BoundedAsync(expanded, ct).ConfigureAwait(false);
        }
    }

    private static bool AllowedRedirect(Uri source, Uri destination)
    {
        if (!AddonStreamProvider.TryGetDirectUrl(destination.AbsoluteUri, out _)) return false;
        var from = source.GetLeftPart(UriPartial.Authority);
        var to = destination.GetLeftPart(UriPartial.Authority);
        return from == to || from == "https://opensubtitles-v3.strem.io" && to == "https://subs5.strem.io";
    }

    private static async Task<byte[]> BoundedAsync(HttpContent content, CancellationToken ct)
    {
        await content.LoadIntoBufferAsync(MaxBytes, ct).ConfigureAwait(false);
        var bytes = await content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        if (bytes.Length is 0 or > MaxBytes) throw Unavailable();
        return bytes;
    }

    private const string Clock = @"(?:[0-9]{1,3}:)?[0-5][0-9]:[0-5][0-9]";
    private static readonly Regex Cue = new($@"^{Clock}[,.][0-9]{{3}}\s+-->\s+{Clock}[,.][0-9]{{3}}(?:\s|$)",
        RegexOptions.NonBacktracking);
    private static readonly Regex Dialogue = new($@"^Dialogue:\s*(?:Marked=)?[0-9]*,\s*{Clock}\.[0-9]{{2}},\s*{Clock}\.[0-9]{{2}},.+",
        RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // The URL often has no extension. Check the document and a real cue before handing it to the decoder.
    private static string Format(byte[] data)
    {
        var text = new UTF8Encoding(false, true).GetString(data).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (text.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t'))) throw Unavailable();
        using var lines = new StringReader(text);
        var first = lines.ReadLine()?.Trim() ?? "";
        if (first.Equals("[Script Info]", StringComparison.OrdinalIgnoreCase))
        {
            bool events = false, legacy = false;
            while (lines.ReadLine() is { } field)
            {
                var line = field.Trim();
                if (line.StartsWith('[')) events = line.Equals("[Events]", StringComparison.OrdinalIgnoreCase);
                if (line.Equals("[V4 Styles]", StringComparison.OrdinalIgnoreCase) ||
                    line.Equals("ScriptType: v4.00", StringComparison.OrdinalIgnoreCase)) legacy = true;
                if (events && Dialogue.IsMatch(line)) return legacy ? "ssa" : "ass";
            }
        }
        else if (first == "WEBVTT" || first.StartsWith("WEBVTT ", StringComparison.Ordinal))
        {
            while (lines.ReadLine() is { } line)
                if (Cue.IsMatch(line.Trim()) && !string.IsNullOrWhiteSpace(lines.ReadLine())) return "vtt";
        }
        else
        {
            var timing = int.TryParse(first, out _) ? lines.ReadLine()?.Trim() : first;
            if (timing != null && Cue.IsMatch(timing) && !string.IsNullOrWhiteSpace(lines.ReadLine())) return "srt";
        }
        throw Unavailable();
    }

    private static StreamDiscoveryException Unavailable() => new("Could not load this subtitle.");

    public ValueTask DisposeAsync()
    {
        lock (files) return new(closing ??= ReleaseAsync());
    }

    private async Task ReleaseAsync()
    {
        await lifetime.CancelAsync().ConfigureAwait(false);
        await writer.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!Directory.Exists(folder) || File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)) return;
            foreach (var path in files.Values) Delete(path);
            Directory.Delete(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        finally
        {
            files.Clear();
            lifetime.Dispose();
            writer.Release();
        }
    }

    private static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

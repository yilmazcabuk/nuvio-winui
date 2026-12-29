using System.Text.Json;
using System.Text.RegularExpressions;
using Nuvio.Application.Details;

namespace Nuvio.Infrastructure.Metadata;

/// <summary>Best-effort portraits for public Cinemeta credits with no provider photo.</summary>
public sealed partial class ImdbPortraits(HttpClient client) : ICreditPortraits
{
    private static readonly HttpClient Public = new(new HttpClientHandler
    {
        UseCookies = false, UseDefaultCredentials = false, AllowAutoRedirect = false
    }) { Timeout = TimeSpan.FromSeconds(3), MaxResponseContentBufferSize = 128 * 1024 };

    private readonly SemaphoreSlim pending = new(3);
    private readonly Dictionary<string, string> photos = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> oldest = new();

    public ImdbPortraits() : this(Public) { }

    public bool Supports(string manifest, string id) =>
        manifest == "https://v3-cinemeta.strem.io/manifest.json" && id is { Length: >= 9 and <= 12 } &&
        id.StartsWith("tt", StringComparison.Ordinal) && id.Skip(2).All(char.IsAsciiDigit);

    [GeneratedRegex(@"\A\p{L}[\p{L}\p{M} .'’\-]{1,95}\z")]
    private static partial Regex PersonName();

    [GeneratedRegex(@"\Ahttps://m\.media-amazon\.com/images/M/[A-Za-z0-9@_-]{1,256}\._V1_\.jpg\z")]
    private static partial Regex Portrait();

    public async Task<string?> FindAsync(string name, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!PersonName().IsMatch(name)) return null;
        await pending.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            lock (photos)
                if (photos.TryGetValue(name, out var cached)) return cached;
            var photo = await LookupAsync(name, ct).ConfigureAwait(false);
            if (photo == null) return null;
            lock (photos)
            {
                if (photos.TryAdd(name, photo)) oldest.Enqueue(name);
                if (oldest.Count > 128) photos.Remove(oldest.Dequeue());
            }
            return photo;
        }
        finally { pending.Release(); }
    }

    private async Task<string?> LookupAsync(string name, CancellationToken ct)
    {
        try
        {
            var url = $"https://v3.sg.media-imdb.com/suggestion/x/{Uri.EscapeDataString(name)}.json";
            var bytes = await client.GetByteArrayAsync(url, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            if (Field(json.RootElement, "d") is not { ValueKind: JsonValueKind.Array } rows) return null;

            // Check uniqueness before inspecting images. A namesake without a photo is still ambiguous.
            var people = rows.EnumerateArray().Where(row =>
                Text(row, "id") is { Length: > 2 and <= 18 } id && id.StartsWith("nm", StringComparison.Ordinal) &&
                id.Skip(2).All(char.IsAsciiDigit) &&
                string.Equals(Text(row, "l"), name, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if (people.Length != 1 || Text(Field(people[0], "i"), "imageUrl") is not { } photo ||
                !Portrait().IsMatch(photo)) return null;
            return photo.Replace("._V1_.jpg", "._V1_UX240_.jpg", StringComparison.Ordinal);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        // JsonElement.GetString also rejects incomplete Unicode escapes with InvalidOperationException.
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException or InvalidOperationException) { return null; }
    }

    private static JsonElement Field(JsonElement row, string key) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key, out var value) ? value : default;

    private static string? Text(JsonElement row, string key) =>
        Field(row, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
}

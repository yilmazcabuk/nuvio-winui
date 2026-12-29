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
    private sealed record Person(string Id, string? Photo);
    private readonly Dictionary<string, Person[]> people = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> oldest = new();

    public ImdbPortraits() : this(Public) { }

    public bool Supports(string manifest, string id) =>
        manifest == "https://v3-cinemeta.strem.io/manifest.json" && id is { Length: >= 9 and <= 12 } &&
        id.StartsWith("tt", StringComparison.Ordinal) && id.Skip(2).All(char.IsAsciiDigit);

    [GeneratedRegex(@"\A\p{L}[\p{L}\p{M} .'’\-]{1,95}\z")]
    private static partial Regex PersonName();

    [GeneratedRegex(@"\Ahttps://m\.media-amazon\.com/images/M/[A-Za-z0-9@_-]{1,256}\._V1_\.jpg\z")]
    private static partial Regex Portrait();

    public Task<string?> FindAsync(string name, CancellationToken ct) => FindAsync(name, null, ct);

    public async Task<string?> FindAsync(string name, string? imdbId, CancellationToken ct)
    {
        var candidates = await ResolveAsync(name, ct).ConfigureAwait(false);
        if (imdbId == null) return candidates is [var only] ? only.Photo : null;
        return candidates.FirstOrDefault(p => p.Id == imdbId)?.Photo;
    }

    public async Task<string?> PersonIdAsync(string name, CancellationToken ct) =>
        await ResolveAsync(name, ct).ConfigureAwait(false) is [var only] ? only.Id : null;

    private async Task<Person[]> ResolveAsync(string name, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!PersonName().IsMatch(name)) return [];
        await pending.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            lock (people)
                if (people.TryGetValue(name, out var cached)) return cached;
            var candidates = await LookupAsync(name, ct).ConfigureAwait(false);
            if (candidates.Length == 0) return [];
            lock (people)
            {
                if (people.TryAdd(name, candidates)) oldest.Enqueue(name);
                if (oldest.Count > 128) people.Remove(oldest.Dequeue());
                return people[name];
            }
        }
        finally { pending.Release(); }
    }

    private async Task<Person[]> LookupAsync(string name, CancellationToken ct)
    {
        try
        {
            var url = $"https://v3.sg.media-imdb.com/suggestion/x/{Uri.EscapeDataString(name)}.json";
            var bytes = await client.GetByteArrayAsync(url, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            if (Field(json.RootElement, "d") is not { ValueKind: JsonValueKind.Array } rows) return [];

            // Keep namesakes even without photos. A later title-specific ID can disambiguate
            // them from this cache without another request or a guess based on popularity.
            return rows.EnumerateArray().Where(row =>
                Text(row, "id") is { Length: > 2 and <= 18 } id && id.StartsWith("nm", StringComparison.Ordinal) &&
                id.Skip(2).All(char.IsAsciiDigit) &&
                string.Equals(Text(row, "l"), name, StringComparison.OrdinalIgnoreCase)).Take(16).Select(row =>
                {
                    var image = Text(Field(row, "i"), "imageUrl");
                    return new Person(Text(row, "id")!, image != null && Portrait().IsMatch(image)
                        ? image.Replace("._V1_.jpg", "._V1_UX240_.jpg", StringComparison.Ordinal) : null);
                }).ToArray();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return []; }
        // JsonElement.GetString also rejects incomplete Unicode escapes with InvalidOperationException.
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException or InvalidOperationException) { return []; }
    }

    private static JsonElement Field(JsonElement row, string key) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key, out var value) ? value : default;

    private static string? Text(JsonElement row, string key) =>
        Field(row, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
}

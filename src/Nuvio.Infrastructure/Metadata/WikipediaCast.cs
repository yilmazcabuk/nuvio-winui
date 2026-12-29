using System.Text.Json;
using Nuvio.Application.Details;
using Nuvio.Domain.Metadata;

namespace Nuvio.Infrastructure.Metadata;

/// <summary>Read simple cast list entries from an English article identified by the title's Wikidata item.</summary>
public static class WikipediaCast
{
    public static async Task<CharacterCredits> ReadAsync(HttpClient client, string article, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        const string prefix = "https://en.wikipedia.org/wiki/";
        if (article is not { Length: <= 1024 } || !article.StartsWith(prefix, StringComparison.Ordinal)) return new([]);
        var key = Uri.UnescapeDataString(article[prefix.Length..]).Replace(' ', '_');
        if (key is "" or "." or ".." || key.Length > 255 || key.Any(char.IsControl) ||
            key.IndexOfAny(['/', '\\', ':', '?', '#', '%', '[', ']', '{', '}', '<', '>', '|']) >= 0) return new([]);

        using var request = new HttpRequestMessage(HttpMethod.Get,
            "https://en.wikipedia.org/w/rest.php/v1/page/" + Uri.EscapeDataString(key));
        request.Headers.UserAgent.ParseAdd("Nuvio-WinUI/1.0 (https://github.com/yilmazcabuk/nuvio-winui)");
        request.Headers.Accept.ParseAdd("application/json");
        try
        {
            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return new([]);
            var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            var page = json.RootElement;
            if (page.ValueKind != JsonValueKind.Object || !page.TryGetProperty("key", out var title) ||
                title.GetString() != key || !page.TryGetProperty("id", out var id) || !id.TryGetInt64(out var pageId) ||
                pageId <= 0 || !page.TryGetProperty("source", out var source) ||
                source.GetString() is not { Length: > 0 and <= 524288 } text) return new([]);
            var people = ReadPeople(text).GroupBy(person => person.Name, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() == 1).Take(100).Select(group => group.Single()).ToArray();
            return people.Length == 0 ? new([]) : new(people, pageId);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new([]); }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException or InvalidOperationException)
        {
            return new([]);
        }
    }

    private static IEnumerable<CreditProfile> ReadPeople(string text)
    {
        using var reader = new StringReader(text);
        var inCast = false;
        var remaining = 500;
        while (reader.ReadLine()?.Trim() is { } line)
        {
            if (line.StartsWith("==", StringComparison.Ordinal) && !line.StartsWith("===", StringComparison.Ordinal))
            {
                if (inCast) yield break;
                var heading = line.Trim('=').Trim();
                inCast = heading.Equals("Cast", StringComparison.OrdinalIgnoreCase) ||
                    heading.Equals("Cast and characters", StringComparison.OrdinalIgnoreCase);
            }
            if (!inCast) continue;
            if (--remaining < 0) yield break;
            if (!line.StartsWith('*') || line.Length > 2048) continue;
            var reference = line.IndexOf("<ref", StringComparison.OrdinalIgnoreCase);
            if (reference >= 0) line = line[..reference];
            var fields = line.TrimStart('*').Split(" as ", StringSplitOptions.TrimEntries);
            if (fields.Length != 2 || Label(fields[0]) is not { } actor) continue;
            // A comma usually introduces a character biography, which can contain spoilers.
            var comma = fields[1].IndexOf(',');
            if (Label(comma < 0 ? fields[1] : fields[1][..comma].Trim()) is { } role)
                yield return new(actor, Character: role);
        }
    }

    // Accept plain text or one complete internal link, including a display label.
    private static string? Label(string value)
    {
        if (value.StartsWith("[[", StringComparison.Ordinal) && value.EndsWith("]]", StringComparison.Ordinal))
        {
            var link = value[2..^2].Split('|', StringSplitOptions.TrimEntries);
            if (link.Length > 2 || link[0].Length == 0 || link[0].IndexOfAny([':', '[', ']', '<', '>', '{', '}']) >= 0)
                return null;
            value = link[^1];
        }
        return value.Length is > 0 and <= 96 && value.Any(char.IsLetter) && !value.Any(char.IsControl) &&
            !value.Contains("''") && value.IndexOfAny(['[', ']', '{', '}', '<', '>', ':', '|', '&', '=']) < 0 ? value : null;
    }
}

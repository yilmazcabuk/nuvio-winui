using System.Globalization;
using System.Text.Json;
using Nuvio.Application.Details;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Metadata;

namespace Nuvio.Infrastructure.Metadata;

/// <summary>Resolve credits and critic scores for public film and series IDs.</summary>
public sealed class WikidataFilmography(HttpClient client) : IPersonFilmography, ITomatometerSource
{
    private static readonly HttpClient Public = new(new HttpClientHandler
    {
        UseCookies = false, UseDefaultCredentials = false, AllowAutoRedirect = false
    }) { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 1024 * 1024 };

    public WikidataFilmography() : this(Public) { }

    private static bool ImdbId(string? id, string prefix) => id is { Length: >= 9 and <= 12 } &&
        id.StartsWith(prefix, StringComparison.Ordinal) && id.Skip(2).All(char.IsAsciiDigit);

    public Task<FilmographyCredit[]?> FindAsync(string imdbPersonId, CancellationToken ct) =>
        TitlesAsync("P345", ImdbId(imdbPersonId, "nm") ? imdbPersonId : null, ct);

    public Task<FilmographyCredit[]?> FindByTmdbIdAsync(int tmdbPersonId, CancellationToken ct) =>
        TitlesAsync("P4985", tmdbPersonId > 0 ? tmdbPersonId.ToString(CultureInfo.InvariantCulture) : null, ct);

    private sealed record ScoreRow(string Work, Tomatometer Rating);

    public async Task<Tomatometer?> FindTomatometerAsync(string imdbTitleId, string type, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!ImdbId(imdbTitleId, "tt") || type is not ("movie" or "series")) return null;
        // Require both Rotten Tomatoes and its Tomatometer method. Other P444 statements
        // include audience scores and an average of critics' ratings out of ten.
        var query = $$"""
            SELECT DISTINCT ?id ?work ?path ?score ?date WHERE {
              VALUES ?id { "{{imdbTitleId}}" }
              ?work wdt:P345 ?id ; wdt:P1258 ?path ; p:P444 ?statement .
              ?statement ps:P444 ?score ; pq:P447 wd:Q105584 ; pq:P459 wd:Q108403393 ; a wikibase:BestRank .
              OPTIONAL { ?statement pq:P585 ?date . }
            }
            ORDER BY DESC(?date)
            LIMIT 32
            """;
        var prefix = type == "movie" ? "m/" : "tv/";
        var rows = await QueryAsync(query, ReadScore, ct).ConfigureAwait(false);
        if (rows is not { Length: > 0 and < 32 } || rows.Any(r =>
            r.Work != rows[0].Work || r.Rating.Path != rows[0].Rating.Path)) return null;
        var latest = rows.Max(r => r.Rating.AsOf);
        var matches = rows.Select(r => r.Rating).Where(r => r.AsOf == latest).Distinct().ToArray();
        return matches is [var only] ? only : null;

        ScoreRow? ReadScore(JsonElement row)
        {
            if (Value(row, "id") != imdbTitleId || Value(row, "work") is not { Length: > 0 } work ||
                Value(row, "path") is not { Length: <= 256 } path || !path.StartsWith(prefix, StringComparison.Ordinal) ||
                path.Length == prefix.Length || !path.Skip(prefix.Length).All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') ||
                Value(row, "score") is not { Length: >= 2 and <= 4 } raw || !raw.EndsWith('%') ||
                !int.TryParse(raw.AsSpan(0, raw.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var percent) ||
                percent is < 0 or > 100) return null;
            DateOnly? asOf = null;
            if (Value(row, "date") is { } rawDate)
            {
                if (!DateTimeOffset.TryParseExact(rawDate, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var date)) return null;
                asOf = DateOnly.FromDateTime(date.UtcDateTime);
            }
            return new(work, new(percent, path, asOf));
        }
    }

    private static string Languages()
    {
        var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return language is { Length: 2 } and not ("en" or "iv") && language.All(char.IsAsciiLetter)
            ? language + ",en" : "en";
    }

    private sealed record TitleRow(FilmographyCredit Credit, bool Acting, string? PersonArticle, string? WorkArticle);

    private async Task<FilmographyCredit[]?> TitlesAsync(string property, string? id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (id == null) return null;
        // Cast, directors, screenwriters, producers, creators and voice actors. Use the earliest
        // release or series start date across territories. Exclude episodes and non-video works.
        // Only cast and voice statements for this same person and work can supply characters.
        var query = $$"""
            SELECT ?id ?type ?workLabel ?characterLabel ?characterName ?personArticle ?performances ?workArticle
                   (MAX(?performer) AS ?acting)
                   (MIN(YEAR(?date)) AS ?year) (SAMPLE(?original) AS ?fallback) WHERE {
              ?person wdt:{{property}} "{{id}}" .
              VALUES ?role { wdt:P161 wdt:P57 wdt:P58 wdt:P162 wdt:P170 wdt:P725 }
              ?work ?role ?person ; wdt:P345 ?id ; wdt:P31 ?kind .
              VALUES (?kind ?type) {
                (wd:Q11424 "movie") (wd:Q506240 "movie") (wd:Q24862 "movie")
                (wd:Q202866 "movie") (wd:Q93204 "movie")
                (wd:Q5398426 "series") (wd:Q1259759 "series") (wd:Q581714 "series")
              }
              BIND(IF(?role IN (wdt:P161, wdt:P725), 1, 0) AS ?performer)
              OPTIONAL { ?personArticle schema:about ?person ; schema:isPartOf <https://en.wikipedia.org/> . }
              OPTIONAL {
                ?person wdt:P1283 ?filmography .
                ?performances schema:about ?filmography ; schema:isPartOf <https://en.wikipedia.org/> .
              }
              OPTIONAL { ?workArticle schema:about ?work ; schema:isPartOf <https://en.wikipedia.org/> . }
              OPTIONAL {
                VALUES (?statement ?actor) { (p:P161 ps:P161) (p:P725 ps:P725) }
                ?work ?statement ?performance .
                ?performance ?actor ?person ; a wikibase:BestRank .
                OPTIONAL { ?performance pq:P453 ?character . }
                OPTIONAL { ?performance pq:P4633 ?characterName . }
              }
              OPTIONAL { ?work (wdt:P577|wdt:P580) ?date . }
              OPTIONAL { ?work wdt:P1476 ?original . }
              SERVICE wikibase:label { bd:serviceParam wikibase:language "{{Languages()}}". }
            }
            GROUP BY ?id ?type ?workLabel ?characterLabel ?characterName ?personArticle ?performances ?workArticle
            ORDER BY DESC(?year)
            LIMIT 500
            """;
        var rows = await QueryAsync(query, ReadCredit, ct).ConfigureAwait(false);
        if (rows == null) return null;
        var credits = rows.Select(row => row.Credit).ToArray();
        var articles = rows.Select(row => row.PersonArticle).OfType<string>().Distinct().Take(2).ToArray();
        if (articles.Length != 1) return credits;

        // At most one additional page for the entire grid. Join by the work's article link,
        // never by its localized title. A crew row or a known character cannot be overwritten.
        var known = credits.Where(credit => credit.Character != null).Select(credit => credit.Title.ContentId).ToHashSet();
        bool NeedsRole(TitleRow row) => row.Acting && row.WorkArticle != null && !known.Contains(row.Credit.Title.ContentId);
        if (!rows.Any(NeedsRole)) return credits;
        var article = await WikipediaFilmography.ReadAsync(client, articles[0], ct).ConfigureAwait(false);
        for (var i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            if (NeedsRole(row) && WikipediaCast.ArticleKey(row.WorkArticle!) is { } key && article.Roles.TryGetValue(key, out var role))
                credits[i] = row.Credit with { Character = role, WikipediaPageId = article.PageId };
        }
        return credits;
    }

    private sealed record CastRow(CreditProfile? Person, string? Article);

    public async Task<CharacterCredits> CharactersAsync(string imdbTitleId, IReadOnlySet<string> requested, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (requested.Count == 0 || !ImdbId(imdbTitleId, "tt")) return new([]);
        // Match public catalog names in English or the shared multilingual label. Only
        // character names follow the UI language, with the credited text as a fallback.
        var query = $$"""
            SELECT DISTINCT ?who (STR(?label) AS ?name) ?characterLabel ?role ?article WHERE {
              ?work wdt:P345 "{{imdbTitleId}}" .
              OPTIONAL { ?article schema:about ?work ; schema:isPartOf <https://en.wikipedia.org/> . }
              OPTIONAL {
                ?work p:P161 ?cast .
                ?cast ps:P161 ?actor .
                ?actor wdt:P345 ?who ; rdfs:label ?label .
                FILTER(LANG(?label) IN ("en","mul"))
                OPTIONAL { ?cast pq:P453 ?character . }
                OPTIONAL { ?cast pq:P4633 ?role . }
              }
              SERVICE wikibase:label { bd:serviceParam wikibase:language "{{Languages()}}". }
            }
            LIMIT 500
            """;
        var rows = await QueryAsync(query, row => new CastRow(ReadPerson(row), Value(row, "article")), ct).ConfigureAwait(false);
        if (rows == null) return new([]);
        // Keep a unique person ID even when the role is missing. Never reintroduce
        // a name that belongs to multiple people through a text-only article.
        // Only the title ID goes into the query. Match the visible names locally.
        var names = rows.Select(row => row.Person).OfType<CreditProfile>().Where(person => requested.Contains(person.Name))
            .ToLookup(person => person.Name, StringComparer.OrdinalIgnoreCase);
        var people = names
            .Where(group => group.Select(p => p.ImdbId).Distinct().Count() == 1)
            .ToDictionary(group => group.Key, group => group.FirstOrDefault(p => p.Character != null) ?? group.First(),
                StringComparer.OrdinalIgnoreCase);
        if (names.Count == requested.Count && people.Values.All(p => p.Character != null)) return new(people.Values.ToArray());

        // Follow only the article associated with this exact IMDb title, never a free-text search.
        var articles = rows.Select(row => row.Article).OfType<string>().Distinct().Take(2).ToArray();
        if (articles.Length != 1) return new(people.Values.ToArray());
        var article = await WikipediaCast.ReadAsync(client, articles[0], ct).ConfigureAwait(false);
        bool usedArticle = false;
        foreach (var row in article.People)
        {
            if (row.Character == null || !requested.Contains(row.Name)) continue;
            if (people.TryGetValue(row.Name, out var match))
            {
                if (match.Character != null) continue;
                people[row.Name] = match with { Character = row.Character };
            }
            else if (!names.Contains(row.Name)) people.Add(row.Name, row);
            else continue;
            usedArticle = true;
        }
        return new(people.Values.ToArray(), usedArticle ? article.WikipediaPageId : null);
    }

    private async Task<T[]?> QueryAsync<T>(string query, Func<JsonElement, T?> read, CancellationToken ct) where T : class
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            "https://query.wikidata.org/sparql?format=json&query=" + Uri.EscapeDataString(query));
        request.Headers.UserAgent.ParseAdd("Nuvio-WinUI/1.0 (https://github.com/yilmazcabuk/nuvio-winui)");
        request.Headers.Accept.ParseAdd("application/sparql-results+json");
        try
        {
            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            var rows = Field(Field(json.RootElement, "results"), "bindings");
            if (rows.ValueKind != JsonValueKind.Array) return null;
            return rows.EnumerateArray().Take(500).Select(read).OfType<T>().ToArray();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static TitleRow? ReadCredit(JsonElement row)
    {
        var id = Value(row, "id");
        var type = Value(row, "type");
        if (id == null || !ImdbId(id, "tt") || type is not ("movie" or "series")) return null;
        var name = Label(row, "workLabel") ?? Label(row, "fallback");
        if (name == null) return null;
        var year = Value(row, "year");
        var title = new LibraryTitle(id, type, name)
        {
            ReleaseInfo = year is { Length: 4 } && year.All(char.IsAsciiDigit) ? year : null,
            Poster = $"https://images.metahub.space/poster/medium/{id}/img",
            Background = $"https://images.metahub.space/background/large/{id}/img"
        };
        var acting = Value(row, "acting") == "1";
        var character = acting ? Label(row, "characterLabel") ?? Label(row, "characterName") : null;
        return new(new(title, character), acting, Value(row, "performances") ?? Value(row, "personArticle"),
            Value(row, "workArticle"));
    }

    private static CreditProfile? ReadPerson(JsonElement row)
    {
        var id = Value(row, "who");
        if (!ImdbId(id, "nm") || Label(row, "name") is not { } name) return null;
        return new(name, Character: Label(row, "characterLabel") ?? Label(row, "role"), ImdbId: id);
    }

    private static string? Label(JsonElement row, string key)
    {
        var text = Value(row, key);
        if (text is not { Length: > 0 and <= 512 } || text.Contains("://") || text.Any(char.IsControl)) return null;
        // The label service returns a bare entity ID when neither requested language is available.
        return text.Length > 1 && text[0] == 'Q' && text.Skip(1).All(char.IsAsciiDigit) ? null : text;
    }

    private static JsonElement Field(JsonElement item, string key) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value) ? value : default;

    private static string? Value(JsonElement row, string key) =>
        Field(Field(row, key), "value") is { ValueKind: JsonValueKind.String } value ? value.GetString()?.Trim() : null;
}

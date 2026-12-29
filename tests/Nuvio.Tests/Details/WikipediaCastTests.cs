using System.Net;
using System.Text.Json;
using Nuvio.Domain.Metadata;
using Nuvio.Infrastructure.Metadata;

namespace Nuvio.Tests.Details;

public sealed class WikipediaCastTests
{
    private const string Article = "https://en.wikipedia.org/wiki/A_Film%2C_Here";
    private const string Key = "A_Film,_Here";

    [Fact]
    public async Task UsesOnlyCastBulletsAndPreservesTheSourcePageForAttribution()
    {
        const string source = """
            == Plot ==
            * Not a credit as Nobody
            == Cast and characters ==
            === Main ===
            *[[Alex Doe]]  as [[The Pilot]]<ref name="source">{{cite web|url=https://example.test}}</ref>
            * [[Zoë Lane (actor)|Zoë Lane]] as [[Example (character)|Kim]], the pilot's friend
            ** Lee Morgan  as  Dr. Mae "May" Hill
            Additional names as prose
            ==Production==
            * Wrong Person as Extra
            """;
        using var client = new HttpClient(new Handler(JsonSerializer.Serialize(new { key = Key, id = 345, source })));
        var credits = await WikipediaCast.ReadAsync(client, Article, default);
        Assert.Equal(345L, credits.WikipediaPageId);
        Assert.Equal([
            new CreditProfile("Alex Doe", Character: "The Pilot"),
            new CreditProfile("Zoë Lane", Character: "Kim"),
            new CreditProfile("Lee Morgan", Character: "Dr. Mae \"May\" Hill")
        ], credits.People);
    }

    [Fact]
    public async Task AmbiguousAndMalformedCreditsAreSkipped()
    {
        var source = """
            ==Cast==
            * Pat as One
            * [[PAT]] as Two
            * [[File:Pic.jpg|Jen]] as Lead
            * [[Actor]] as {{template}}
            * Somebody as <b>Bad</b>
            * Another as https://untrusted.test
            * [[Person]] as [[Missing
            * Someone as First as Second
            * Valid as Sam<ref name="n"/>
            """ + "\n* Too Long as " + new string('x', 97);
        using var client = new HttpClient(new Handler(JsonSerializer.Serialize(new { key = Key, id = 345, source })));
        var credits = await WikipediaCast.ReadAsync(client, Article, default);
        Assert.Equal(new CreditProfile("Valid", Character: "Sam"), Assert.Single(credits.People));
    }

    [Fact]
    public async Task OnlyEnglishArticleSitelinksCanProduceRequests()
    {
        using var client = new HttpClient(new Handler(null));
        foreach (var article in new[] { "", "https://en.wikipedia.org.evil.test/wiki/A", "https://en.wikipedia.org@evil.test/wiki/A",
            "https://fr.wikipedia.org/wiki/A", "https://en.wikipedia.org/wiki/%2e%2e", Article + "/extra",
            Article + "%2Fextra", Article + "%252Fextra", Article + "%5Cextra", Article + "?q=secret",
            Article + "#fragment", Article + "%0Aheader", Article + new string('x', 300) })
            Assert.Empty((await WikipediaCast.ReadAsync(client, article, default)).People);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WikipediaCast.ReadAsync(client, Article, new(true)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not json")]
    [InlineData("""{"key":"Other","id":1,"source":"==Cast==\n* One as Two"}""")]
    [InlineData("""{"key":"A_Film,_Here","id":-1,"source":"==Cast==\n* One as Two"}""")]
    [InlineData("""{"key":"A_Film,_Here","id":"x","source":"==Cast==\n* One as Two"}""")]
    [InlineData("""{"key":"A_Film,_Here","id":3,"source":"==Plot==\n* One as Two"}""")]
    public async Task NoAttributionWhenThePageIsMissingInvalidOrHasNoMatches(string? payload)
    {
        using var client = new HttpClient(new Handler(payload));
        var credits = await WikipediaCast.ReadAsync(client, Article, default);
        Assert.Empty(credits.People);
        Assert.Null(credits.WikipediaPageId);
    }

    private sealed class Handler(string? payload) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https://en.wikipedia.org/w/rest.php/v1/page/A_Film%2C_Here", request.RequestUri!.AbsoluteUri);
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Contains("Nuvio-WinUI", request.Headers.UserAgent.ToString());
            Assert.Null(request.Headers.Authorization);
            return Task.FromResult(new HttpResponseMessage(payload == null ? HttpStatusCode.NotFound : HttpStatusCode.OK)
            {
                Content = new StringContent(payload ?? "")
            });
        }
    }
}

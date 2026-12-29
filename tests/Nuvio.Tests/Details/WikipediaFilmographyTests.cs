using System.Net;
using System.Text.Json;
using Nuvio.Infrastructure.Metadata;

namespace Nuvio.Tests.Details;

public sealed class WikipediaFilmographyTests
{
    private const string Article = "https://en.wikipedia.org/wiki/Zo%C3%AB_Lane";

    [Fact]
    public async Task UsesLinkTargetsAndPreservesColumnsAcrossRowSpans()
    {
        const string source = """
            == Filmography ==
            {| class="wikitable"
            |+Films
            !Year
            !Title
            !Director
            !Role
            !Notes
            |-
            |rowspan="2"|2005
            |''[[Dusk (film)|Dusk]]''
            |rowspan=2 |[[Someone]]
            |[[Mae (character)|Mae]]
            |English
            |-
            |''[[La nuit]]''
            |Sam
            |French
            |}
            ===Television===
            {| class="wikitable sortable"
            !Year !! Title !! Character
            |-
            |2020 || ''[[Dusk (TV series)|Dusk]]'' || rowspan="2" | The Captain
            |-
            |2022 || ''[[Dusk Returns]]''
            |}
            """;
        using var client = new HttpClient(new Handler(source));
        var (page, roles) = await WikipediaFilmography.ReadAsync(client, Article, default);
        Assert.Equal(123L, page);
        Assert.Equal(4, roles.Count);
        Assert.Equal("Mae", roles["Dusk_(film)"]);
        Assert.Equal("Sam", roles["La_nuit"]);
        Assert.Equal("The Captain", roles["Dusk_(TV_series)"]);
        Assert.Equal("The Captain", roles["Dusk_Returns"]);
    }

    [Fact]
    public async Task CrewSectionsConflictingLinksAndUnsafeOrMissingRolesLeaveNoAttribution()
    {
        const string source = """
            ==Filmography==
            {| class="wikitable"
            !Year !! Title !! Role
            |-
            |2005 || ''[[Same]]'' || Joe
            |-
            |2006 || ''[[Same|Other display]]'' || John
            |-
            |2007 || ''Unlinked'' || Fake
            |-
            |2008 || ''[[No role]]'' || {{unknown}}
            |-
            |2009 || ''[[File:Title|Title]]'' || Sam
            |-
            |2010 || ''[[Crew]]'' || Director
            |}
            ===As director===
            {| class="wikitable"
            !Year !! Title !! Role
            |-
            |2011 || ''[[Feature]]'' || Cinematographer
            |}
            ==Awards==
            {| class="wikitable"
            !Year !! Title !! Role
            |-
            |2012 || ''[[Example]]'' || Winner
            |}
            """;
        using var client = new HttpClient(new Handler(source));
        var (page, roles) = await WikipediaFilmography.ReadAsync(client, Article, default);
        Assert.Empty(roles);
        Assert.Null(page);
        Assert.Empty((await WikipediaFilmography.ReadAsync(client, Article + "%2Fother", default)).Roles);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WikipediaFilmography.ReadAsync(client, Article, new(true)));
    }

    private sealed class Handler(string source) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https://en.wikipedia.org/w/rest.php/v1/page/Zo%C3%AB_Lane", request.RequestUri!.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { id = 123, key = "Zoë_Lane", source }))
            });
        }
    }
}

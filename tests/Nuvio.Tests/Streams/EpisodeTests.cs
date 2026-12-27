using Nuvio.Domain.Streams;

namespace Nuvio.Tests.Streams;

public sealed class EpisodeTests
{
    private static readonly Episode Saved = new("old", 1, 2, "");

    [Fact]
    public void ResumeUsesTheCurrentProvidersIdForTheSameEpisode()
    {
        Episode reassigned = new("old", 2, 2, "Another season");
        Episode current = new("new", 1, 2, "The reef");
        Assert.Same(current, Saved.ResolveForResume([reassigned, current]));
        Assert.Null(Saved.ResolveForResume([reassigned]));
    }

    [Fact]
    public void AmbiguousEpisodesRequireExplicitSelection()
    {
        Assert.Null(Saved.ResolveForResume([Saved, new("other", 1, 2, "Alternate cut")]));
    }
}

namespace Nuvio.Domain.Servers;

/// <summary>The displayed episode page belongs to one series on one profile connection.</summary>
public sealed record ServerSeriesWatch(Guid ServerId, ServerItem Series, ServerPage Episodes, string? Cursor = null)
{
    // The last page alone cannot prove that every episode in earlier pages was watched.
    public bool FullyWatched => Cursor == null && Episodes.Next == null && Episodes.Items.Length > 0 &&
        Episodes.Items.All(item => item.Kind == ServerItemKind.Episode && item.ParentId == Series.Id && item.Played);

    public ServerSeriesWatch Edit(string episodeId, bool played)
    {
        var index = Array.FindIndex(Episodes.Items, item => item.Id == episodeId);
        if (Series.Kind != ServerItemKind.Series || index < 0 || Episodes.Items[index].Kind != ServerItemKind.Episode ||
            Episodes.Items[index].ParentId != Series.Id)
            throw new ArgumentException("Select an episode from this series.", nameof(episodeId));
        if (Episodes.Items[index].Played == played) return this;
        var updated = Episodes.Items.ToArray();
        updated[index] = updated[index] with { Played = played };
        return Reconcile(Episodes with { Items = updated });
    }

    public ServerSeriesWatch Reconcile(ServerPage page)
    {
        var updated = this with { Episodes = page };
        return updated with { Series = Series with { Played = updated.FullyWatched } };
    }
}

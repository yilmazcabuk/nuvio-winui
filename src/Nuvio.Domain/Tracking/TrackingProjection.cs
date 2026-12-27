namespace Nuvio.Domain.Tracking;

public static class TrackingProjection
{
    private const long ConfirmationWindow = 180_000;

    public static TrackingSnapshot Display(TrackerState account, long now)
    {
        var snapshot = account.Snapshot;
        var active = account.Optimistic.Where(p => now - p.UpdatedAt < ConfirmationWindow &&
            snapshot.Hidden?.Any(p.Title.SameTitle) != true).ToArray();
        var result = snapshot with
        {
            Lists = snapshot.Lists.Where(l => !account.HiddenLists.Contains(l.Id)).ToArray(),
            Playback = [.. active, .. snapshot.Playback.Where(row => !active.Any(item => item.Title.Matches(row.Title)))]
        };
        return account.Pending.Aggregate(result, (current, edit) => Apply(current, edit, account.Provider));
    }

    public static TrackerState Received(TrackerState account, TrackingSnapshot snapshot, long now) =>
        account with
        {
            Snapshot = snapshot,
            Optimistic = account.Optimistic.Where(p => now - p.UpdatedAt < ConfirmationWindow &&
                snapshot.Hidden?.Any(p.Title.SameTitle) != true && !snapshot.Watched.Any(p.Title.Matches) &&
                !snapshot.Playback.Any(r => r.Title.Matches(p.Title) &&
                    (r.UpdatedAt >= p.UpdatedAt || Math.Abs(r.Percent - p.Percent) < .5))).ToArray()
        };

    public static bool Confirmed(TrackingSnapshot snapshot, TrackingEdit edit)
    {
        if (edit.IsList)
        {
            var list = snapshot.Lists.FirstOrDefault(l => l.Id == edit.ListId);
            return list != null && list.Titles.Any(edit.Title.SameTitle) == (edit.Action == TrackingAction.Add);
        }
        return edit.Action == TrackingAction.Watch && snapshot.Watched.Any(edit.Title.Matches);
    }

    public static TrackingSnapshot Apply(TrackingSnapshot source, TrackingEdit edit, Tracker provider)
    {
        var title = edit.Title;
        if (edit.IsList)
        {
            var moved = source with
            {
                Activity = null,
                Lists = source.Lists.Select(list => list.Id != edit.ListId && provider != Tracker.Simkl ? list : list with
                {
                    Titles = edit.Action == TrackingAction.Remove || list.Id != edit.ListId
                        ? list.Titles.Where(t => !t.SameTitle(title)).ToArray()
                        : [title, .. list.Titles.Where(t => !t.SameTitle(title))]
                }).ToArray()
            };
            if (provider != Tracker.Simkl) return moved;
            var hidden = (source.Hidden ?? []).Where(t => !title.SameTitle(t)).ToArray();
            return edit.ListId is "hold" or "dropped"
                ? moved with
                {
                    Hidden = [title, .. hidden],
                    Playback = source.Playback.Where(p => !title.SameTitle(p.Title)).ToArray()
                }
                : moved with { Hidden = hidden };
        }
        var rest = source.Watched.Where(t => !t.Matches(title)).ToArray();
        return edit.Action switch
        {
            TrackingAction.Watch => source with
            {
                Watched = [title, .. rest], Playback = source.Playback.Where(p => !p.Title.Matches(title)).ToArray()
            },
            TrackingAction.Unwatch => source with { Watched = rest },
            _ => source
        };
    }
}

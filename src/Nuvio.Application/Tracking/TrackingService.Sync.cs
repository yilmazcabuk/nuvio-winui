using Nuvio.Domain.Playback;
using Nuvio.Domain.Tracking;

namespace Nuvio.Application.Tracking;

public sealed partial class TrackingService
{
    public Task RefreshAsync(CancellationToken ct = default) => Source is { } provider
        ? RefreshAsync(provider, ct) : Task.CompletedTask;

    public async Task RefreshAsync(Tracker provider, CancellationToken ct = default)
    {
        CancellationTokenSource work;
        lock (selection) work = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.Token, refresh.Token);
        using (work)
        {
            var account = Connected(provider);
            var gate = gates[provider];
            await gate.WaitAsync(work.Token).ConfigureAwait(false);
            try
            {
                var captured = Require(data, account);
                var snapshot = await AuthorizedAsync(account, (state, token) => remote.ReadAsync(state, token), work.Token)
                    .ConfigureAwait(false);
                work.Token.ThrowIfCancellationRequested();
                var confirmed = captured.Pending.Where(e => !captured.HiddenLists.Contains(e.ListId) &&
                    TrackingProjection.Confirmed(snapshot, e)).Select(e => e.Revision).ToHashSet();
                await UpdateAsync(account, state => TrackingProjection.Received(state, snapshot, Now) with
                {
                    Pending = state.Pending.Where(e => !confirmed.Contains(e.Revision)).ToArray()
                }, work.Token)
                    .ConfigureAwait(false);
                await FlushAsync(account, work.Token).ConfigureAwait(false);
            }
            finally { gate.Release(); }
        }
    }

    public async Task EditAsync(Tracker provider, TrackingTitle title, TrackingAction action, string listId = "",
        CancellationToken ct = default)
    {
        var state = Connected(provider);
        var edit = new TrackingEdit(Guid.NewGuid(), action, title, listId, 0, Now);
        if (!title.ValidFor(provider) || edit.IsReport || !Enum.IsDefined(action) ||
            edit.IsList && (title.HasEpisode || !state.Snapshot.Lists.Any(l => l.Id == listId && l.Writable)) ||
            provider == Tracker.Simkl && action == TrackingAction.Remove ||
            !edit.IsList && (title.Series != title.HasEpisode || listId.Length != 0))
            throw new TrackingException(TrackingFailure.InvalidInput);
        using var work = Link(ct);
        await UpdateAsync(state, current =>
        {
            var pending = current.Pending.Where(e => !edit.Replaces(e, provider)).Append(edit).ToArray();
            if (pending.Length > 500) throw new TrackingException(TrackingFailure.InvalidInput);
            return current with { Pending = pending };
        }, work.Token).ConfigureAwait(false);

        await gates[provider].WaitAsync(work.Token).ConfigureAwait(false);
        try { await FlushAsync(state, work.Token).ConfigureAwait(false); }
        finally { gates[provider].Release(); }
    }

    private async Task FlushAsync(TrackerState state, CancellationToken ct)
    {
        foreach (var edit in Require(data, state).Pending)
        {
            var current = Require(data, state);
            if (!current.Pending.Contains(edit)) continue;
            if (edit.IsList && !current.Snapshot.Lists.Any(l => l.Id == edit.ListId && l.Writable))
                throw new TrackingException(TrackingFailure.Rejected);
            await SendAsync(state, edit, ct).ConfigureAwait(false);
            await UpdateAsync(state, latest => latest with
            {
                // An edit captured while awaiting this response has its own revision.
                Pending = latest.Pending.Where(p => p.Revision != edit.Revision).ToArray(),
                Snapshot = TrackingProjection.Apply(latest.Snapshot, edit, latest.Provider),
                Optimistic = latest.Optimistic.Where(p => !p.Title.Matches(edit.Title) ||
                    edit.Action != TrackingAction.Watch).ToArray()
            }, ct).ConfigureAwait(false);
        }
    }

    private async Task<T> AuthorizedAsync<T>(TrackerState expected,
        Func<TrackerState, CancellationToken, Task<T>> send, CancellationToken ct)
    {
        var state = Require(data, expected);
        var renew = state.Account.ExpiresAt <= Now + 60_000;
        if (!renew)
        {
            try { return await send(state, ct).ConfigureAwait(false); }
            catch (TrackingException ex) when (ex.Reason == TrackingFailure.Expired) { }
        }
        if (state.Account.Refresh.Length == 0) throw new TrackingException(TrackingFailure.Expired);
        var renewed = await remote.RenewAsync(state.Account, ct).ConfigureAwait(false);
        if (renewed.Subject != state.Account.Subject || renewed.Provider != state.Provider)
            throw new TrackingException(TrackingFailure.Expired);
        await UpdateAsync(expected, a => a with { Account = renewed }, lifetime.Token).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return await send(Require(data, expected), ct).ConfigureAwait(false);
    }

    private Task SendAsync(TrackerState state, TrackingEdit edit, CancellationToken ct) =>
        AuthorizedAsync(state, async (current, token) =>
        {
            if (edit.IsReport && !current.ReportPlayback) throw new OperationCanceledException();
            await remote.SendAsync(current.Account, edit, token).ConfigureAwait(false);
            return true;
        }, ct);

    internal Guid[] ReportTargets(PlaybackSession session) =>
        session.ProfileId == slot && session.IsCatalog && TrackingTitle.ExternalId(session.ParentMetaId) != null
            ? data.Accounts.Where(a => a.ReportPlayback).Select(a => a.Connection).ToArray() : [];

    internal async Task ReportAsync(Guid connection, TrackingTitle title, TrackingAction action, double percent,
        bool seek, CancellationToken ct)
    {
        var state = data.Accounts.FirstOrDefault(a => a.Connection == connection && a.ReportPlayback);
        if (state == null || seek && state.Provider != Tracker.Trakt || !title.ValidFor(state.Provider)) return;
        var gate = gates[state.Provider];
        using var work = Link(ct);
        await gate.WaitAsync(work.Token).ConfigureAwait(false);
        try
        {
            var edit = new TrackingEdit(Guid.NewGuid(), action, title, "", percent, Now);
            await SendAsync(state, edit, work.Token).ConfigureAwait(false);
            if (action == TrackingAction.Start) return;
            await UpdateAsync(state, latest =>
            {
                var positions = latest.Optimistic.Where(p => !p.Title.Matches(title)).Take(99);
                if (percent is > 0 and < 90) positions = positions.Prepend(new(title, percent, Now));
                return latest with { Optimistic = positions.ToArray() };
            }, work.Token).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }
}

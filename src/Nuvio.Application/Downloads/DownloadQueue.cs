using Nuvio.Application.Playback;
using Nuvio.Domain.Downloads;
using Nuvio.Domain.Playback;

namespace Nuvio.Application.Downloads;

/// <summary>One lazy profile queue. All transitions, including transfer callbacks, share a single writer.</summary>
public sealed partial class DownloadQueue(int slot, IDownloadStore store, params IDownloadEngine[] engines)
{
    private sealed class Run(Guid id)
    {
        public Guid Id => id;
        public CancellationTokenSource Cancellation { get; } = new();
        public Task Work { get; set; } = Task.CompletedTask;
    }

    private readonly SemaphoreSlim writer = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly Lock closing = new();
    private Task? shutdown;
    private Run? active;
    private DownloadRecord[]? rows;
    private bool stopped;

    public Task<IReadOnlyList<Download>> ListAsync(CancellationToken ct = default) =>
        EditAsync<IReadOnlyList<Download>>(() => Task.FromResult<IReadOnlyList<Download>>(
            rows!.Select(row => row.Item).ToArray()), ct);

    public Task OpenFolderAsync(Action<string> reveal, CancellationToken ct = default) => EditAsync(() =>
    {
        ct.ThrowIfCancellationRequested();
        reveal(store.GetFolder());
        return Task.FromResult(true);
    }, ct);

    public Task<Guid> EnqueueAsync(PlaybackRequest request, CancellationToken ct = default) =>
        AddAsync(request.Session, request.Source, request.OriginalLanguage, DownloadKind.Direct, ct);

    public Task<Guid> AddVideoAsync(string title, string url, CancellationToken ct = default) =>
        AddAsync(Standalone(title), url, null, DownloadKind.Direct, ct);

    private PlaybackSession Standalone(string title)
    {
        var key = $"download:{Guid.NewGuid():N}";
        return new PlaybackSession(slot, key, key, title.Trim());
    }

    private Task<Guid> AddAsync(PlaybackSession session, string source, string? originalLanguage,
        DownloadKind kind, CancellationToken ct) => EditAsync(async () =>
    {
        if (session.ProfileId != slot || string.IsNullOrWhiteSpace(session.Title))
            throw new DownloadException("Choose a title in this profile.");
        Engine(kind).Validate(source);
        var previous = rows!.FirstOrDefault(row => session.IsSameItem(row.Item.Session));
        if (previous != null && !previous.Item.CanResume)
            throw new DownloadException("This title is already in Downloads.");
        var id = previous?.Item.Id ?? Guid.NewGuid();
        var item = new Download(id, session, kind);
        var next = new DownloadRecord(item, source, originalLanguage);
        if (previous != null && previous.Source == source && previous.Item.Kind == kind)
            next = previous with { Item = previous.Item with { Status = DownloadStatus.Queued, Error = null } };
        await SaveAsync([.. rows!.Where(row => row.Item.Id != id), next], ct).ConfigureAwait(false);
        Schedule();
        return id;
    }, ct);

    public Task ResumeAsync(Guid? id = null, CancellationToken ct = default) => EditAsync(async () =>
    {
        await SaveAsync(rows!.Select(row => Matches(row, id) && row.Item.CanResume
            ? Status(row, DownloadStatus.Queued) : row).ToArray(), ct).ConfigureAwait(false);
        Schedule();
        return true;
    }, ct);

    public async Task PauseAsync(Guid? id = null, CancellationToken ct = default)
    {
        var drain = await EditAsync(async () =>
        {
            await SaveAsync(rows!.Select(row => Matches(row, id) && row.Item.CanPause
                ? Status(row, DownloadStatus.Paused) : row).ToArray(), ct).ConfigureAwait(false);
            return CancelActive(id);
        }, ct).ConfigureAwait(false);
        await drain.ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var drain = await EditAsync(async () =>
        {
            await ReplaceAsync(Status(Find(id), DownloadStatus.Removing), ct).ConfigureAwait(false);
            return CancelActive(id);
        }, ct).ConfigureAwait(false);
        await drain.ConfigureAwait(false);
        // A persisted tombstone prevents a late checkpoint or interrupted delete from reviving a job.
        await EditAsync(async () =>
        {
            if (rows!.Any(row => row.Item.Id == id && row.Item.Status == DownloadStatus.Removing))
            {
                await store.DeleteAsync(id).ConfigureAwait(false);
                await SaveAsync(rows!.Where(row => row.Item.Id != id).ToArray(), default).ConfigureAwait(false);
            }
            return true;
        }, default).ConfigureAwait(false);
    }

    public Task<PlaybackRequest> PlaybackAsync(Guid id, CancellationToken ct = default) => EditAsync(async () =>
    {
        var row = Find(id);
        if (row.Item.Status != DownloadStatus.Completed)
            throw new DownloadException("Wait for the download to finish.");
        var path = await store.PlaybackPathAsync(row.Item, ct).ConfigureAwait(false);
        if (path == null)
        {
            await ReplaceAsync(Status(row, DownloadStatus.Failed, "The downloaded file is missing or incomplete."), ct)
                .ConfigureAwait(false);
            throw new DownloadException("Download this video again.");
        }
        return new PlaybackRequest(row.Item.Session, path, row.OriginalLanguage);
    }, ct);

    public Task SaveCaptionAsync(Guid id, string url, string language, CancellationToken ct = default) =>
        EditAsync(async () =>
        {
            var row = Find(id);
            if (row.Item.Status != DownloadStatus.Completed || Engine(DownloadKind.Direct) is not ICaptionDownloader captions)
                throw new DownloadException("Download the video before adding captions.");
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.Token);
            await captions.SaveAsync(id, url, language, operation.Token).ConfigureAwait(false);
            await ReplaceAsync(row with { Item = row.Item with { CaptionLanguage = language } }, default).ConfigureAwait(false);
            return true;
        }, ct);

    private Task CancelActive(Guid? id)
    {
        if (active == null || id != null && active.Id != id) return Task.CompletedTask;
        active.Cancellation.Cancel();
        return active.Work;
    }

    private static bool Matches(DownloadRecord row, Guid? id) => id == null || row.Item.Id == id;
    private static DownloadRecord Status(DownloadRecord row, DownloadStatus status, string? error = null) =>
        row with { Item = row.Item with { Status = status, Error = error } };

    private IDownloadEngine Engine(DownloadKind kind) =>
        engines.FirstOrDefault(engine => engine.Kind == kind) ?? throw new DownloadException("This source is unavailable.");

    private DownloadRecord Find(Guid id) => rows!.FirstOrDefault(row => row.Item.Id == id)
        ?? throw new DownloadException("This download is no longer available.");

    private async Task<T> EditAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await writer.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (stopped) throw new DownloadException("This profile is closed.");
            if (rows == null)
            {
                var saved = await store.OpenAsync(ct).ConfigureAwait(false);
                rows = saved.Select(row => row.Item.CanPause ? Status(row, DownloadStatus.Paused) : row).ToArray();
            }
            return await action().ConfigureAwait(false);
        }
        catch (Exception error) when (error is not (OperationCanceledException or DownloadException or OutOfMemoryException))
        {
            throw new DownloadException("Downloads are unavailable. Check disk space or close another instance.");
        }
        finally { writer.Release(); }
    }

    private Task ReplaceAsync(DownloadRecord updated, CancellationToken ct = default) =>
        SaveAsync(rows!.Select(row => row.Item.Id == updated.Item.Id ? updated : row).ToArray(), ct);

    private async Task SaveAsync(DownloadRecord[] next, CancellationToken ct)
    {
        await store.SaveAsync(next, ct).ConfigureAwait(false);
        rows = next;
    }

    public Task StopAsync()
    {
        lock (closing) return shutdown ??= StopCoreAsync();
    }

    private async Task StopCoreAsync()
    {
        lifetime.Cancel();
        Task drain;
        await writer.WaitAsync().ConfigureAwait(false);
        try
        {
            stopped = true;
            drain = CancelActive(null);
        }
        finally { writer.Release(); }
        await Task.WhenAll(drain, EndPreviewAsync()).ConfigureAwait(false);
        foreach (var engine in engines) engine.Dispose();
        store.Dispose();
    }
}

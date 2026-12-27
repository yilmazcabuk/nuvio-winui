using System.Security.Cryptography;
using System.Text;
using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Library;
using Nuvio.Infrastructure.Library;

namespace Nuvio.Tests.Library;

public sealed class SavedLibraryServiceTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-saved-");
    private readonly Server server = new();
    private static readonly LibraryTitle Film = new("tmdb:Ab/42?x=1", "Movie", "Secret film")
    {
        Poster = "cover", PosterShape = "LANDSCAPE", Background = "back", Description = "Synopsis",
        ReleaseInfo = "1984", Runtime = "99", ImdbRating = 7.5f, Genres = ["Drama", "History"],
        AddonBaseUrl = "https://example.invalid", Status = "watching", StatusUpdatedAt = 77
    };

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(1_234);
    }

    // Reversible test delegates let us verify the storage boundary without a Windows user account.
    private static byte[] Reverse(byte[] data) => data.Reverse().ToArray();
    private ProtectedLibraryStore Store(string client) => new(Path.Combine(root.FullName, client), Reverse, Reverse);
    private SavedLibraryService Open(string client = "A") => new(Store(client), 1, new Clock(), server);
    private Task<SavedLibraryState> ReadAsync(string client = "A") => Store(client).ReadAsync(1, CancellationToken.None);

    [Fact]
    public async Task GuestEditsAreDurableWithoutCreatingRemoteWorkOrCrossingProfiles()
    {
        var guest = new SavedLibraryService(Store("guest"), 1, new Clock());
        await guest.AddAsync(Film);
        var otherCase = Film with { ContentId = Film.ContentId.ToLowerInvariant(), AddedAt = 900 };
        await guest.AddAsync(otherCase);
        Assert.False(await guest.SyncAsync());
        var reopened = new SavedLibraryService(Store("guest"), 1, new Clock());
        var items = await reopened.ListAsync();
        Assert.Equal([Film.ContentId, otherCase.ContentId], items.Select(item => item.ContentId));
        Assert.Equal(1_234, items[0].AddedAt);
        Assert.Equal(900, items[1].AddedAt);
        Assert.Empty((await ReadAsync("guest")).Pending);
        Assert.Empty(await new SavedLibraryService(Store("guest"), 2, new Clock()).ListAsync());
        Assert.Empty(await Open().ListAsync());
        var file = Assert.Single(root.GetFiles("*", SearchOption.AllDirectories));
        Assert.DoesNotContain(Film.Name, Encoding.UTF8.GetString(await File.ReadAllBytesAsync(file.FullName)));
        await Assert.ThrowsAsync<LibrarySyncException>(() => guest.AddAsync(Film with { ContentType = "series" }));
        await reopened.RemoveAsync(otherCase.ContentId);
        Assert.Equal(Film.ContentType, Assert.Single(await guest.ListAsync()).ContentType);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(" stray")]
    [InlineData("stray ")]
    [InlineData("a\nb")]
    public async Task AmbiguousEditsNeverReachStorage(string id)
    {
        await Assert.ThrowsAsync<LibrarySyncException>(() => Open().AddAsync(Film with { ContentId = id }));
        await Assert.ThrowsAsync<LibrarySyncException>(() => Open().RemoveAsync(id));
        Assert.Empty(root.GetFiles("*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task OnlySnapshotsOrNonemptyPagesRequireAReload()
    {
        Assert.True(await Open().SyncAsync());
        Assert.False(await Open().SyncAsync());
        server.Put(Film);
        Assert.True(await Open().SyncAsync());
        Assert.False(await Open().SyncAsync());
        await Open().RemoveAsync(Film.ContentId);
        Assert.True(await Open().SyncAsync());
        Assert.False(await Open().SyncAsync());
    }

    [Fact]
    public async Task ReconcileRepairsMissedCommitsWithoutLosingPendingEdits()
    {
        var removed = Film with { ContentId = "server-removed" };
        var local = Film with { ContentId = "local" };
        server.Put(removed);
        server.Put(local);
        await Open().SyncAsync();

        // Two earlier transactions become visible after the cursor has already passed them.
        server.CommitBehindCursor(Film, removed.ContentId);
        Assert.False(await Open().SyncAsync());
        Assert.Contains(removed.ContentId, (await ReadAsync()).Items.Keys);
        await Open().RemoveAsync(local.ContentId);
        await Open().AddAsync(Film with { ContentId = "queued" });
        Assert.True(await Open().ReconcileAsync());
        var state = await ReadAsync();
        Assert.Empty(state.Pending);
        Assert.Equal(2, state.Items.Count);
        Assert.Contains(Film.ContentId, state.Items.Keys);
        Assert.Contains("queued", state.Items.Keys);
        await Open("B").SyncAsync();
        Assert.Equal(state.Items.Keys.Order(), (await ReadAsync("B")).Items.Keys.Order());
    }

    [Fact]
    public async Task SnapshotReplaysConcurrentChangesWhileOfflineEditsWinUntilAcknowledged()
    {
        var removed = Film with { ContentId = "removed" };
        var addedDuringSnapshot = Film with { ContentId = "during", AddedAt = 99 };
        server.Put(removed);
        server.Put(Film with { Name = "old" });
        await Open().AddAsync(Film);
        await Open().RemoveAsync(removed.ContentId);
        server.AfterSnapshotRows = () =>
        {
            server.Put(addedDuringSnapshot);
            server.Delete(Film.ContentId);
            server.Put(removed);
        };
        server.FailBatch = 1;
        await Assert.ThrowsAsync<IOException>(() => Open().SyncAsync());
        Assert.Equal([2L], server.Since);
        var local = await ReadAsync();
        Assert.Equal(5, local.Cursor);
        Assert.Equal(Film.Name, local.Items[Film.ContentId].Name);
        Assert.Equal(addedDuringSnapshot.Name, local.Items[addedDuringSnapshot.ContentId].Name);
        Assert.DoesNotContain(removed.ContentId, local.Items.Keys);
        Assert.Equal(2, local.Pending.Count);

        await Open("B").SyncAsync();
        await Open().SyncAsync();
        await Open("B").SyncAsync();
        var other = await ReadAsync("B");
        Assert.Empty((await ReadAsync()).Pending);
        Assert.DoesNotContain(removed.ContentId, other.Items.Keys);
        var echoed = other.Items[Film.ContentId];
        Assert.Equal(Film.Genres, echoed.Genres);
        Assert.Equal(Film with { AddedAt = 1_234, Genres = echoed.Genres }, echoed);
        Assert.Equal(2, server.Snapshots);
    }

    [Fact]
    public async Task OversizedBatchesSplitWithIndependentAcknowledgements()
    {
        foreach (var id in new[] { "one", "two", "three" }) await Open().AddAsync(Film with { ContentId = id });
        server.UploadLimit = 1;
        server.FailBatch = 4;
        await Assert.ThrowsAsync<IOException>(() => Open().SyncAsync());
        Assert.Equal([3, 1, 2, 1], server.Batches);
        Assert.Equal(2, (await ReadAsync()).Pending.Count);
        await Open().SyncAsync();
        Assert.Equal([3, 1, 2, 1, 2, 1, 1], server.Batches);
        Assert.Empty((await ReadAsync()).Pending);
        await Open("B").SyncAsync();
        Assert.Equal(3, (await ReadAsync("B")).Items.Count);
    }

    [Fact]
    public async Task OversizedSingleTitleStaysPendingWithoutLooping()
    {
        await Open().AddAsync(Film);
        server.UploadLimit = 0;
        await Assert.ThrowsAsync<LibraryBatchTooLargeException>(() => Open().SyncAsync());
        Assert.Single(server.Batches);
        Assert.Single((await ReadAsync()).Pending);
    }

    [Fact]
    public async Task Interrupted501TitlePushAndPullResumeAtTheLastCommittedBatch()
    {
        await Open("B").SyncAsync();
        await Store("A").EditAsync(1, current =>
        {
            foreach (var number in Enumerable.Range(1, 501))
            {
                var title = Film with { ContentId = $"id:{number}" };
                current = current.Edit(title.ContentId, title, sync: true);
            }
            return current;
        }, CancellationToken.None);
        server.FailBatch = 2;
        await Assert.ThrowsAsync<IOException>(() => Open().SyncAsync());
        Assert.Equal([500, 1], server.Batches);
        Assert.Single((await ReadAsync()).Pending);
        await Open().SyncAsync();
        Assert.Equal([500, 1, 1], server.Batches);
        Assert.Empty((await ReadAsync()).Pending);

        server.FailPageAt = 500;
        await Assert.ThrowsAsync<IOException>(() => Open("B").SyncAsync());
        var interrupted = await ReadAsync("B");
        Assert.Equal(500, interrupted.Cursor);
        Assert.Equal(500, interrupted.Items.Count);
        server.FailPageAt = null;
        await Open("B").SyncAsync();
        Assert.Equal(500, server.Since.Last());
        Assert.Equal(501, (await Open("B").ListAsync()).Count);
        Assert.Equal(501, (await ReadAsync("B")).Cursor);
        Assert.Equal(2, server.Snapshots);
    }

    [Fact]
    public async Task DelayedAddAndDeleteAcknowledgementsCannotEraseMoreRecentOfflineEdits()
    {
        var client = Open();
        await client.AddAsync(Film);
        server.AfterPush = () => Open().RemoveAsync(Film.ContentId);
        await client.SyncAsync();
        Assert.Empty(await Open().ListAsync());
        Assert.Single((await ReadAsync()).Pending);

        var newer = Film with { Name = "Edited offline" };
        server.AfterDelete = () => Open().AddAsync(newer);
        await client.SyncAsync();
        Assert.Equal(newer.Name, Assert.Single(await Open().ListAsync()).Name);
        Assert.Single((await ReadAsync()).Pending);
        await Open().SyncAsync();
        await Open("B").SyncAsync();
        Assert.Equal(newer.Name, Assert.Single(await Open("B").ListAsync()).Name);
        Assert.Empty((await ReadAsync()).Pending);
    }

    [Fact]
    public async Task AcknowledgingAnOlderRevisionOfAnUpsertCannotClearTheNewerRevision()
    {
        await Open().AddAsync(Film);
        server.AfterPush = () => Open().AddAsync(Film with { Name = "New choice" });
        await Open().SyncAsync();
        Assert.Single((await ReadAsync()).Pending);
        Assert.Equal("New choice", Assert.Single(await Open().ListAsync()).Name);
        await Open().SyncAsync();
        Assert.Equal([1, 1], server.Batches);
        Assert.Empty((await ReadAsync()).Pending);
    }

    [Fact]
    public async Task CancellationAfterUploadLeavesAnIdempotentRetry()
    {
        using var canceled = new CancellationTokenSource();
        await Open().AddAsync(Film);
        server.AfterPush = canceled.CancelAsync;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Open().SyncAsync(canceled.Token));
        Assert.Single((await ReadAsync()).Pending);
        await Open().SyncAsync();
        await Open("B").SyncAsync();
        Assert.Single(await Open("B").ListAsync());
        Assert.Empty((await ReadAsync()).Pending);
    }

    [Fact]
    public async Task NonAdvancingPageCannotDiscardPendingEditsOrMoveTheCursor()
    {
        await Open().AddAsync(Film);
        server.BadPage = true;
        await Assert.ThrowsAsync<LibrarySyncException>(() => Open().SyncAsync());
        Assert.Single((await ReadAsync()).Pending);
        Assert.Equal(0, (await ReadAsync()).Cursor);
        Assert.Empty(server.Batches);
        server.BadPage = false;
        await Open().SyncAsync();
        Assert.Empty((await ReadAsync()).Pending);
    }

    [Fact]
    public async Task FailedProtectionOrMalformedDataDoesNotReplaceTheSnapshot()
    {
        await Open().AddAsync(Film);
        var file = Assert.Single(root.GetFiles("*", SearchOption.AllDirectories));
        var bytes = await File.ReadAllBytesAsync(file.FullName);
        var failing = new ProtectedLibraryStore(file.DirectoryName!, _ => throw new CryptographicException(), Reverse);
        var service = new SavedLibraryService(failing, 1, new Clock(), server);
        await Assert.ThrowsAsync<IOException>(() => service.RemoveAsync(Film.ContentId));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(file.FullName));
        await File.WriteAllTextAsync(file.FullName, "damaged");
        await Assert.ThrowsAsync<InvalidDataException>(() => Open().RemoveAsync(Film.ContentId));
        Assert.Equal("damaged", await File.ReadAllTextAsync(file.FullName));
        Assert.Single(root.GetFiles("*", SearchOption.AllDirectories));
    }

    public void Dispose() => root.Delete(recursive: true);

    private sealed class Server : ILibraryRemote
    {
        private readonly Dictionary<string, LibraryTitle> rows = new(StringComparer.Ordinal);
        private readonly List<LibraryDelta> events = [];
        public List<long> Since { get; } = [];
        public List<int> Batches { get; } = [];
        public int Snapshots { get; private set; }
        public Action? AfterSnapshotRows { get; set; }
        public Func<Task>? AfterPush { get; set; }
        public Func<Task>? AfterDelete { get; set; }
        public int FailBatch { get; set; }
        public int UploadLimit { get; set; } = 500;
        public long? FailPageAt { get; set; }
        public bool BadPage { get; set; }

        public void CommitBehindCursor(LibraryTitle added, string removed)
        {
            rows.Remove(removed);
            rows.Add(added.ContentId, added);
        }

        public void Put(LibraryTitle title)
        {
            rows[title.ContentId] = title;
            events.Add(new(events.Count + 1, "upsert", title));
        }

        public void Delete(string id)
        {
            if (rows.Remove(id, out var old))
                events.Add(new(events.Count + 1, "delete", new LibraryTitle(id, old.ContentType, "")));
        }

        public Task<long> GetCursorAsync(int slot, CancellationToken ct) => Task.FromResult((long)events.Count);

        public Task<LibrarySnapshot> SnapshotAsync(int slot, CancellationToken ct)
        {
            Snapshots++;
            var items = rows.Values.ToArray();
            AfterSnapshotRows?.Invoke();
            AfterSnapshotRows = null;
            return Task.FromResult(new LibrarySnapshot(items, events.Count));
        }

        public Task<LibraryDeltaPage> DeltasAsync(int slot, long since, int limit, CancellationToken ct)
        {
            Assert.Equal(500, limit);
            Since.Add(since);
            if (since == FailPageAt) throw new IOException();
            if (BadPage) return Task.FromResult(new LibraryDeltaPage([], since, true));
            var page = events.Where(change => change.EventId > since).Take(limit).ToArray();
            var next = page.LastOrDefault()?.EventId ?? since;
            return Task.FromResult(new LibraryDeltaPage(page.Reverse().ToArray(), next, next < events.Count));
        }

        public async Task PushAsync(int slot, IReadOnlyList<LibraryTitle> items, CancellationToken ct)
        {
            Batches.Add(items.Count);
            if (items.Count > UploadLimit) throw new LibraryBatchTooLargeException();
            if (Batches.Count == FailBatch) throw new IOException();
            foreach (var title in items) Put(title);
            if (AfterPush != null) await AfterPush();
            AfterPush = null;
        }

        public async Task DeleteAsync(int slot, string contentId, CancellationToken ct)
        {
            Delete(contentId);
            if (AfterDelete != null) await AfterDelete();
            AfterDelete = null;
        }
    }
}

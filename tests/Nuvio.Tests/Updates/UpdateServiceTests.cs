using Nuvio.Application.Updates;
using Nuvio.Domain.Updates;
using static Nuvio.Tests.Updates.ReleasePolicyTests;

namespace Nuvio.Tests.Updates;

public sealed class UpdateServiceTests
{
    private readonly Feed feed = new();
    private UpdateService Service => new(feed, "0.1.45-beta");
    private static DesktopUpdate Offer => new ReleasePolicy("0.1.45-beta")
        .Select([Release("0.1.46")], UpdateChannel.AllReleases)!;

    [Fact]
    public async Task DismissalSuppressesOnlyAutomaticNoticeForSameTag()
    {
        var hidden = await Service.CheckAsync(UpdateChannel.AllReleases, "0.1.46");
        Assert.Equal("0.1.46", hidden.Available!.Tag);
        Assert.False(hidden.ShouldNotify);
        Assert.True((await Service.CheckAsync(UpdateChannel.AllReleases, "0.1.46", force: true)).ShouldNotify);
        Assert.True((await Service.CheckAsync(UpdateChannel.AllReleases, "0.1.45-beta")).ShouldNotify);
        Assert.Empty(feed.Events);
    }

    [Fact]
    public async Task StableChannelExplainsWaitingWhenOnBeta()
    {
        feed.Releases = [Release("0.1.46-beta")];
        Assert.Equal(new UpdateCheck(null, false, true), await Service.CheckAsync(UpdateChannel.Stable));
        feed.Releases = [];
        Assert.Equal(new UpdateCheck(null, false, false), await Service.CheckAsync(UpdateChannel.Beta));
    }

    [Fact]
    public async Task RejectsIncompleteOrStaleOfferBeforeDownloading()
    {
        feed.Releases = [Release("0.1.46") with { Assets = [new("Nuvio-Windows-x64-0.1.46.msi", 300)] }];
        await Assert.ThrowsAsync<UpdateException>(() => Service.CheckAsync(UpdateChannel.AllReleases));
        await Assert.ThrowsAsync<UpdateException>(() => new UpdateService(feed, "0.1.47").DownloadAsync(Offer));
        Assert.Empty(feed.Events);
    }

    [Fact]
    public async Task CancellationAfterDownloadDiscardsEvenIfTheFeedIgnoresIt()
    {
        using var cancellation = new CancellationTokenSource();
        feed.OnDownload = cancellation.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service.DownloadAsync(Offer, ct: cancellation.Token));
        Assert.Equal(["download", "discard"], feed.Events);
    }

    [Fact]
    public async Task DecliningUpdateDiscardsDownloadWithoutShutdown()
    {
        (await Service.DownloadAsync(Offer)).Dispose();
        Assert.Equal(["download", "discard"], feed.Events);
    }

    [Fact]
    public async Task LaunchWaitsForProfileFlushAndConsumesDownloadOnlyOnce()
    {
        using var verified = await Service.DownloadAsync(Offer);
        var flushed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var installing = verified.InstallAsync(feed, _ => { feed.Events.Add("saving"); return flushed.Task; });
        await Assert.ThrowsAsync<UpdateException>(() => verified.InstallAsync(feed, _ => Task.CompletedTask));
        verified.Dispose();
        Assert.Equal(["download", "saving"], feed.Events);
        flushed.SetResult();
        await installing;
        Assert.Equal(["download", "saving", "launch", "retain", "release"], feed.Events);
    }

    [Fact]
    public async Task FailedFlushNeverReachesInstaller()
    {
        using var verified = await Service.DownloadAsync(Offer);
        var error = await Assert.ThrowsAsync<UpdateException>(() =>
            verified.InstallAsync(feed, _ => throw new IOException("private")));
        Assert.DoesNotContain("private", error.Message);
        Assert.Equal(["download", "discard"], feed.Events);
    }

    [Fact]
    public async Task CancellationDuringFlushNeverReachesInstaller()
    {
        using var verified = await Service.DownloadAsync(Offer);
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            verified.InstallAsync(feed, _ => { cancellation.Cancel(); return Task.CompletedTask; }, cancellation.Token));
        Assert.Equal(["download", "discard"], feed.Events);
    }

    [Fact]
    public async Task FailedHandoffDiscardsFile()
    {
        using var verified = await Service.DownloadAsync(Offer);
        feed.FailLaunch = true;
        await Assert.ThrowsAsync<UpdateException>(() => verified.InstallAsync(feed, _ => Task.CompletedTask));
        Assert.Equal(["download", "launch", "discard"], feed.Events);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData(null, "0191")]
    [InlineData("0191", null)]
    [InlineData("0191", "0192")]
    [InlineData("0191", "019100")]
    public async Task RejectedPublisherLeavesProfileOpen(string? client, string? package)
    {
        using var verified = await Service.DownloadAsync(Offer);
        feed.ClientIdentity = client == null ? null : Convert.FromHexString(client);
        feed.PackageIdentity = package == null ? null : Convert.FromHexString(package);
        await Assert.ThrowsAsync<UpdateException>(() =>
            verified.InstallAsync(feed, _ => { feed.Events.Add("saving"); return Task.CompletedTask; }));
        Assert.Equal(["download", "discard"], feed.Events);
    }

    private sealed class Feed : IUpdateFeed, IUpdateInstaller, IUpdatePackage
    {
        public readonly List<string> Events = [];
        public IReadOnlyList<UpdateRelease> Releases = [Release("0.1.46")];
        public Action? OnDownload;
        public bool FailLaunch;
        // Synthetic identities stand in for the Windows trust service's verified leaf bytes.
        public byte[]? ClientIdentity = [1, 145];
        public byte[]? PackageIdentity = [1, 145];
        public Task VerifyAsync(string path, CancellationToken ct) =>
            ReleasePolicy.SameVerifiedPublisher(ClientIdentity, PackageIdentity)
                ? Task.CompletedTask : throw new UpdateException(UpdateFailure.Publisher, "Wrong publisher.");
        private bool retained;

        public string Path => "verified";
        public Task<IReadOnlyList<UpdateRelease>> ReleasesAsync(CancellationToken ct) => Task.FromResult(Releases);

        public Task<IUpdatePackage> DownloadVerifiedAsync(DesktopUpdate update, IProgress<double>? progress, CancellationToken ct)
        {
            Events.Add("download");
            OnDownload?.Invoke();
            return Task.FromResult<IUpdatePackage>(this);
        }

        public Task StartAsync(string path, CancellationToken ct)
        {
            Assert.Equal(Path, path);
            Events.Add("launch");
            if (FailLaunch) throw new UpdateException(UpdateFailure.Start, "Could not start.");
            return Task.CompletedTask;
        }

        public void RetainForInstaller()
        {
            Events.Add("retain");
            retained = true;
        }

        public void Dispose() => Events.Add(retained ? "release" : "discard");
    }
}

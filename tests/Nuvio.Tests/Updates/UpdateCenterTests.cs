using Nuvio.Application.Updates;
using Nuvio.Domain.Updates;
using Nuvio.Windows.Updates;

namespace Nuvio.Tests.Updates;

public sealed class UpdateCenterTests
{
    [Fact]
    public async Task DismissingBannerKeepsOfferAndOnlyHidesItsBannerUntilRestart()
    {
        var feed = new Feed();
        var store = new Settings();
        UpdateCenter Open() => new(new UpdateService(feed, "0.1.44-beta"), store, "0.1.44-beta");
        var center = Open();
        center.Save(center.Preferences with { CheckAtLaunch = true });
        await center.CheckAsync(false, default);
        var release = Assert.IsType<DesktopUpdate>(center.Notice);
        Assert.True(center.ShowBanner);
        center.DismissBanner();
        Assert.False(center.ShowBanner);
        Assert.Same(release, center.Notice);
        Assert.Null(center.Preferences.IgnoredTag);
        await center.CheckAsync(true, default);
        Assert.False(center.ShowBanner);

        var restarted = Open();
        await restarted.CheckAsync(false, default);
        Assert.True(restarted.ShowBanner);
    }

    [Fact]
    public async Task OnlyOptedInLaunchChecksNotifyOnceAndManualChecksCanResurfaceDismissedVersions()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var store = new DeviceUpdatePreferences(folder.FullName);
            var feed = new Feed();
            UpdateCenter Open() => new(new UpdateService(feed, "0.1.44-beta"), store, "0.1.44-beta");
            var center = Open();
            Assert.Null(await center.CheckAsync(false, default));
            Assert.Equal(0, feed.Calls);
            center.Save(center.Preferences with { CheckAtLaunch = true });
            Assert.True((await center.CheckAsync(false, default))!.ShouldNotify);
            Assert.Null(await center.CheckAsync(false, default));
            Assert.Equal(1, feed.Calls);
            center.Save(center.Preferences with { IgnoredTag = center.Notice!.Tag });
            Assert.Null(center.Notice);

            var reopened = Open();
            Assert.False((await reopened.CheckAsync(false, default))!.ShouldNotify);
            Assert.Null(reopened.Notice);
            await reopened.CheckAsync(true, default);
            Assert.Equal("v0.1.45-beta", reopened.Notice!.Tag);
            reopened.Save(reopened.Preferences.Select(UpdateChannel.Stable));
            Assert.Null(reopened.Notice);
            Assert.Null(reopened.Preferences.IgnoredTag);
            Assert.True((await reopened.CheckAsync(true, default))!.WaitingForStable);
        }
        finally
        {
            File.Delete(Path.Combine(folder.FullName, "updates.json"));
            folder.Delete();
        }
    }

    [Fact]
    public async Task PreviewUsesADifferentChannelWithoutReplacingOrCancellingTheSavedChannelsOffer()
    {
        var feed = new Feed { Wait = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var center = new UpdateCenter(new UpdateService(feed, "0.1.44-beta"), new Settings(), "0.1.44-beta");
        center.Save(center.Preferences with { CheckAtLaunch = true });
        var live = center.CheckAsync(false, default);
        var stable = center.Preview(UpdateChannel.Stable);
        var preview = stable.CheckAsync(true, default);
        feed.Wait.SetResult();
        Assert.True((await preview)!.WaitingForStable);
        var offer = Assert.IsType<DesktopUpdate>((await live)!.Available);
        Assert.Equal(UpdateChannel.AllReleases, center.Preferences.Channel);
        Assert.Equal(offer, center.Notice);
        Assert.Null(stable.Notice);
        var error = await Assert.ThrowsAsync<UpdateException>(() => stable.DownloadAsync(offer, new Progress<double>(), default));
        Assert.Equal(UpdateFailure.Recheck, error.Reason);
    }

    [Fact]
    public async Task StaleChannelOfferRequiresANewCheckBeforeDownloading()
    {
        var center = new UpdateCenter(new UpdateService(new Feed(), "0.1.44-beta"), new Settings(), "0.1.44-beta");
        await center.CheckAsync(true, default);
        var previous = Assert.IsType<DesktopUpdate>(center.Notice);
        center.Save(center.Preferences.Select(UpdateChannel.Stable));
        var error = await Assert.ThrowsAsync<UpdateException>(() =>
            center.DownloadAsync(previous, new Progress<double>(), default));
        Assert.Equal(UpdateFailure.Recheck, error.Reason);
    }

    [Fact]
    public async Task PreviousChannelCannotPublishLateOrReplaceANewerCheck()
    {
        var feed = new Feed { Wait = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var center = new UpdateCenter(new UpdateService(feed, "0.1.44-beta"), new Settings(), "0.1.44-beta");
        var old = center.CheckAsync(true, default);
        center.Save(center.Preferences.Select(UpdateChannel.Stable));
        feed.Wait.SetResult();
        Assert.Null(await old);
        Assert.Null(center.Notice);
    }

    private sealed class Settings : IUpdatePreferences
    {
        private UpdatePreferences current = new();
        public UpdatePreferences Load() => current;
        public void Save(UpdatePreferences preferences) => current = preferences;
    }

    private sealed class Feed : IUpdateFeed
    {
        public int Calls;
        public TaskCompletionSource? Wait;

        public async Task<IReadOnlyList<UpdateRelease>> ReleasesAsync(CancellationToken ct)
        {
            Calls++;
            if (Wait != null) await Wait.Task.WaitAsync(ct);
            return [new("v0.1.45-beta", null, null, false, true,
                [new("Nuvio-Windows-x64-0.1.45-beta.msi", 128), new("SHA256SUMS.txt", 96)])];
        }

        public Task<IUpdatePackage> DownloadVerifiedAsync(DesktopUpdate update, IProgress<double>? progress,
            CancellationToken ct) => throw new InvalidOperationException();
    }
}

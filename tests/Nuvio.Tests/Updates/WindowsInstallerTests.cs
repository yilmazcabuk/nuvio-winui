using Nuvio.Application.Updates;
using Nuvio.Domain.Updates;
using Nuvio.Windows.Updates;

namespace Nuvio.Tests.Updates;

public sealed class WindowsInstallerTests
{
    private static DesktopUpdate Candidate() => new ReleasePolicy("0.1.44-beta").Select(
        [new("v0.1.45-beta", null, null, false, true,
            [new("Nuvio-Windows-x64-0.1.45-beta.msi", 3), new("SHA256SUMS.txt", 90)])],
        UpdateChannel.AllReleases)!;

    [Fact]
    public async Task UnsignedFileCannotStartAnInstallerEvenWithTheExpectedName()
    {
        var update = Candidate();
        var folder = Directory.CreateTempSubdirectory();
        var path = Path.Combine(folder.FullName, update.AssetName);
        try
        {
            await File.WriteAllTextAsync(path, "bad");
            Assert.False(WindowsUpdateInstaller.MatchesPackage(path, update.ProductVersion));
            var error = await Assert.ThrowsAsync<UpdateException>(() =>
                new WindowsUpdateInstaller(update).VerifyAsync(path, default));
            Assert.Equal(UpdateFailure.Publisher, error.Reason);
        }
        finally
        {
            File.Delete(path);
            folder.Delete();
        }
    }

    [Fact]
    public async Task UnrelatedAssetIsRejectedBeforeOpeningThePath()
    {
        var setup = new WindowsUpdateInstaller(Candidate());
        var error = await Assert.ThrowsAsync<UpdateException>(() => setup.VerifyAsync("not-the-installer.msi", default));
        Assert.Equal(UpdateFailure.Incompatible, error.Reason);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            setup.StartAsync("do-not-start.msi", new CancellationToken(true)));
    }
}

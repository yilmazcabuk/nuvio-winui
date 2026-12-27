using Nuvio.Domain.Updates;

namespace Nuvio.Tests.Updates;

public sealed class ReleasePolicyTests
{
    private readonly ReleasePolicy policy = new("0.1.45-beta");

    internal static UpdateRelease Release(string tag, bool draft = false, bool prerelease = false, string? name = null)
    {
        var version = tag.TrimStart('v', 'V');
        return new(tag, name, null, draft, prerelease,
            [new($"Nuvio-Windows-x64-{version}.msi", 300), new("SHA256SUMS.txt", 90)]);
    }

    [Fact]
    public void StableRequiresFinalReleaseFromAllThreeSignals()
    {
        var available = policy.Select([Release("0.1.53", draft: true), Release("0.1.52", prerelease: true),
            Release("0.1.51-beta"), Release("0.1.50", name: "Beta 0.1.50 Hotfix"),
            Release("0.1.46"), Release("v0.1.49")], UpdateChannel.Stable);
        Assert.True(policy.IsPrerelease);
        Assert.Equal("v0.1.49", available!.Tag);
        Assert.Equal(new Version(1, 1, 49), available.ProductVersion);
        Assert.Equal("Nuvio-Windows-x64-0.1.49.msi", available.AssetName);
    }

    [Fact]
    public void DesktopUsesFirstPublishedEvenWhenIncompatible()
    {
        var feed = new[] { Release("0.1.50", draft: true), Release("0.1.48-beta") with { Assets = [] },
            Release("0.1.46-beta"), Release("0.1.49") };
        Assert.Null(policy.Select(feed, UpdateChannel.AllReleases));
        Assert.Equal("0.1.46-beta", policy.Select(feed.Where(r => r.Assets.Count != 0), UpdateChannel.AllReleases)!.Tag);
        Assert.Equal("0.1.49", policy.Select(feed, UpdateChannel.Beta)!.Tag);
    }

    [Fact]
    public void BetaSortsNumericallyThenPrefersFinal()
    {
        UpdateRelease[] releases = [Release("0.1.46-beta.9"), Release("v0.1.46-beta.10"), Release("0.1.46-alpha")];
        Assert.Equal("0.1.46-beta.10", policy.Select(releases, UpdateChannel.Beta)!.Version);
        Assert.Equal(new Version(1, 1, 46), policy.Select(releases, UpdateChannel.Beta)!.ProductVersion);
        Assert.Equal("0.1.46", policy.Select(releases.Append(Release("0.1.46")), UpdateChannel.Beta)!.Version);
    }

    [Theory]
    [InlineData("0.1.44")]
    [InlineData("0.1.45")]
    [InlineData("0.1.45-rc.1")]
    [InlineData("1.0.0")]
    [InlineData("1.1.45")]
    [InlineData("1.01.46")]
    [InlineData("nightly")]
    [InlineData("v1.0.1/../2.0.0")]
    [InlineData("0.1.46\n")]
    [InlineData("0.1.65536")]
    [InlineData("0.256.0")]
    [InlineData("256.0.0")]
    public void BothDisplayVersionAndMsiVersionMustAdvance(string tag)
    {
        Assert.Null(policy.Select([Release(tag)], UpdateChannel.AllReleases));
        Assert.Null(new ReleasePolicy("1.1.45").Select([Release("0.1.46")], UpdateChannel.Beta));
    }

    [Theory]
    [InlineData("Nuvio-Windows-x64-0.1.45.msi")]
    [InlineData("Nuvio-Windows-arm64-0.1.46.msi")]
    [InlineData("Nuvio-Windows-x64-0.1.46.exe")]
    [InlineData("Other-Nuvio-Windows-x64-0.1.46.msi")]
    [InlineData("../Nuvio-Windows-x64-0.1.46.msi")]
    public void NeverFallsBackToUnrelatedAsset(string name)
    {
        var release = Release("0.1.46") with { Assets = [new(name, 300), new("SHA256SUMS.txt", 90)] };
        Assert.Null(policy.Select([release], UpdateChannel.AllReleases));
    }

    [Fact]
    public void RejectsIncompleteOrAmbiguousMetadata()
    {
        var release = Release("v0.1.46");
        var package = release.Assets[0];
        var sums = release.Assets[1];
        Invalid(package);
        Invalid(package, package, sums);
        Invalid(package, sums, sums);
        Invalid(package, sums with { Name = "sha256sums.txt" });
        Invalid(package with { SizeBytes = 0 }, sums);
        Invalid(package with { SizeBytes = DesktopUpdate.MaxInstallerBytes + 1 }, sums);
        Invalid(package, sums with { SizeBytes = DesktopUpdate.MaxManifestBytes + 1 });
        Invalid(package with { Sha256 = new string('z', 64) }, sums);

        void Invalid(params ReleaseAsset[] assets) =>
            Assert.Throws<InvalidReleaseException>(() =>
                policy.Select([release with { Assets = assets }], UpdateChannel.AllReleases));
    }
}

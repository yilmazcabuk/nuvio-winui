using System.Text.RegularExpressions;

namespace Nuvio.Domain.Updates;

public enum UpdateChannel { Stable, Beta, AllReleases }

public sealed record ReleaseAsset(string Name, long SizeBytes, string? Sha256 = null);

public sealed record UpdateRelease(string Tag, string? Title, string? Notes, bool Draft, bool Prerelease,
    IReadOnlyList<ReleaseAsset> Assets);

public sealed class InvalidReleaseException() : Exception("The release has incomplete or ambiguous installer metadata.");

/// <summary>A published x64 MSI and its accompanying manifest must belong to the same version.</summary>
public sealed class DesktopUpdate
{
    public const string ManifestName = "SHA256SUMS.txt";
    public const int MaxManifestBytes = 64 * 1024;
    public const long MaxInstallerBytes = 2L * 1024 * 1024 * 1024;

    public string Tag { get; }
    public string Version { get; }
    public Version ProductVersion { get; }
    public string Title { get; }
    public string Notes { get; }
    public ReleaseAsset Package { get; }
    public ReleaseAsset Manifest { get; }
    public string AssetName => Package.Name;
    public long SizeBytes => Package.SizeBytes;

    private DesktopUpdate(UpdateRelease release, string version, Version productVersion, ReleaseAsset package,
        ReleaseAsset manifest)
    {
        Tag = release.Tag;
        Version = version;
        ProductVersion = productVersion;
        Title = string.IsNullOrWhiteSpace(release.Title) ? release.Tag : release.Title;
        Notes = release.Notes ?? "";
        Package = package;
        Manifest = manifest;
    }

    internal static DesktopUpdate? Match(UpdateRelease release, string version, Version productVersion)
    {
        var expected = $"Nuvio-Windows-x64-{version}.msi";
        var package = Find(expected, MaxInstallerBytes);
        return package == null ? null : new(release, version, productVersion, package,
            Find(ManifestName, MaxManifestBytes) ?? throw new InvalidReleaseException());

        ReleaseAsset? Find(string name, long limit)
        {
            ReleaseAsset? match = null;
            foreach (var asset in release.Assets)
            {
                if (!string.Equals(asset.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                if (match != null || name != asset.Name || asset.SizeBytes < 1 || asset.SizeBytes > limit ||
                    asset.Sha256 is { } digest && (digest.Length != 64 || !digest.All(char.IsAsciiHexDigit)))
                    throw new InvalidReleaseException();
                match = asset;
            }
            return match;
        }
    }
}

public sealed class ReleasePolicy(string installedVersion)
{
    private readonly Build installed = Build.Parse(installedVersion) ??
        throw new ArgumentException("Expected a Windows release version.", nameof(installedVersion));

    public bool IsPrerelease => installed.Stage != Stage.Final;

    // Both identities must come from a successful platform trust check. Missing identities never match.
    public static bool SameVerifiedPublisher(ReadOnlySpan<byte> installed, ReadOnlySpan<byte> package) =>
        !installed.IsEmpty && installed.SequenceEqual(package);

    public bool IsUpgrade(DesktopUpdate update) =>
        Build.Parse(update.Tag) is { } build && build.IsUpgradeFrom(installed);

    public DesktopUpdate? Select(IEnumerable<UpdateRelease> releases, UpdateChannel channel)
    {
        if (!Enum.IsDefined(channel)) throw new ArgumentOutOfRangeException(nameof(channel));
        var published = releases.Where(r => !r.Draft);
        // The original desktop channel examines only the first published release.
        if (channel == UpdateChannel.AllReleases) published = published.Take(1);
        var candidates = from release in published
                         let build = Build.Parse(release.Tag)
                         where build != null && build.IsUpgradeFrom(installed)
                         where channel != UpdateChannel.Stable ||
                             build.Stage == Stage.Final && !release.Prerelease &&
                             !PrereleaseTitle.IsMatch(release.Title ?? "")
                         orderby build.Number descending, build.Stage descending, build.Sequence descending
                         select (release, build);

        foreach (var (release, build) in candidates)
            if (DesktopUpdate.Match(release, build.Version, build.Product) is { } update) return update;
        return null;
    }

    private static readonly Regex PrereleaseTitle = new(@"(?:^|[\s._-])(alpha|beta|rc|preview)(?:[\s._-]|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private enum Stage { Alpha, Beta, Preview, Rc, Final }

    private sealed record Build(string Version, Version Number, Stage Stage, int Sequence)
    {
        // The previous Windows client promotes major zero to one when creating its MSI.
        // A stable promotion or a 0.x to 1.x transition may still have the same or a lower ProductVersion.
        public Version Product => new(Math.Max(1, Number.Major), Number.Minor, Number.Build);

        public bool IsUpgradeFrom(Build previous) => Number > previous.Number && Product > previous.Product;

        private static readonly Regex Format = new(
            @"\A[vV]?(?<version>(?<number>[0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,5})(?:-(?<stage>alpha|beta|preview|rc)(?:\.(?<sequence>0|[1-9][0-9]{0,8}))?)?)\z",
            RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

        public static Build? Parse(string tag)
        {
            var match = Format.Match(tag);
            if (!match.Success) return null;
            var core = match.Groups["number"].Value;
            if (!System.Version.TryParse(core, out var number) || number.ToString() != core ||
                number.Major > 255 || number.Minor > 255 || number.Build > 65535) return null;
            var stage = match.Groups["stage"].Value switch
            {
                "alpha" => Stage.Alpha, "beta" => Stage.Beta, "preview" => Stage.Preview,
                "rc" => Stage.Rc, _ => Stage.Final
            };
            var sequence = int.TryParse(match.Groups["sequence"].Value, out int value) ? value : -1;
            return new(match.Groups["version"].Value, number, stage, sequence);
        }
    }
}

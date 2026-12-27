using System.Net;
using System.Net.Sockets;
using System.Text;
using Nuvio.Windows.Integration;

namespace Nuvio.Tests.Integration;

public sealed class ActivationTests : IDisposable
{
    private readonly DirectoryInfo sandbox = Directory.CreateTempSubdirectory();
    private string Preview => Path.Combine(sandbox.FullName, "Preview");
    private string Kotlin => Path.Combine(sandbox.FullName, "Legacy");
    public void Dispose() => sandbox.Delete(recursive: true);

    [Theory]
    [InlineData("nuvio://meta?media_type=movie&imdb_id=tt123", LinkKind.Details, "tt123", "movie")]
    [InlineData("nuvio://tmdb/tv/641", LinkKind.Details, "tmdb:641", "series")]
    [InlineData("nuvio://details/shows/abc_12", LinkKind.Details, "abc_12", "series")]
    [InlineData("nuvio://movie/imdb:tt123", LinkKind.Details, "tt123", "movie")]
    [InlineData("nuvio://party/abc-123", LinkKind.Party, "ABC123", "")]
    [InlineData("nuvio://downloads", LinkKind.Downloads, "", "")]
    [InlineData("stremio://example.invalid/config/manifest.json?x=1", LinkKind.Addon, "https://example.invalid/config/manifest.json?x=1", "")]
    [InlineData("nuvio://example.invalid/manifest.json", LinkKind.Addon, "https://example.invalid/manifest.json", "")]
    public void OnlyParsesNavigation(string input, LinkKind kind, string value, string media)
    {
        var link = Assert.IsType<AppLink>(AppLink.Parse(input));
        Assert.Equal((kind, value, media), (link.Kind, link.Value, link.MediaType));
        Assert.Equal(kind.ToString(), link.ToString());
    }

    [Theory]
    [InlineData("https://example.invalid/manifest.json")]
    [InlineData("nuvio://auth/callback?token=test")]
    [InlineData("nuvio://movie/x%2Fy")]
    [InlineData("nuvio://movie/X\nEND")]
    [InlineData("nuvio://downloads#auth")]
    [InlineData("nuvio://party/ABC")]
    [InlineData("stremio://user:pw@example.invalid/manifest.json")]
    [InlineData("stremio://example.invalid/a%0Ab")]
    [InlineData("file:///C:/media")]
    public void RejectsAmbiguousOrUnsupportedLaunches(string input) => Assert.Null(AppLink.Parse(input));

    [Fact]
    public void OwnerReceivesValidatedLinksOrFocusUntilItReleasesTheLock()
    {
        List<IReadOnlyList<AppLink>> received = [];
        Assert.Equal(LaunchStatus.Primary, DesktopInstance.Start(Preview, Kotlin, [], batch =>
        {
            received.Add(batch);
            return true;
        }, out var owner));
        using (owner)
        {
            AppLink[] links = [AppLink.Parse("nuvio://party/ABC123")!, AppLink.Parse("stremio://example.invalid/a")!];
            Assert.Equal(LaunchStatus.Forwarded, DesktopInstance.Start(Preview, Kotlin, links, _ => false, out var secondary));
            Assert.Null(secondary);
            Assert.Equal(LaunchStatus.Forwarded, DesktopInstance.Start(Preview, Kotlin, [], _ => false, out _));
            Assert.Equal(links, received[0]);
            Assert.Empty(received[1]);
            Assert.False(Directory.Exists(Kotlin));
        }
        Assert.False(File.Exists(Path.Combine(Preview, "instance.ipc")));
        Assert.Equal(LaunchStatus.Primary, DesktopInstance.Start(Preview, null, [], _ => false, out var next));
        next!.Dispose();
    }

    [Fact]
    public async Task ReusedSocketCannotObtainPrivateLinksOrBecomeAnotherWriter()
    {
        using var held = Hold(Preview);
        using var socket = Endpoint(Preview);
        var second = Task.Run(() => DesktopInstance.Start(Preview, null,
            [AppLink.Parse("stremio://example.invalid/private/manifest.json")!], _ => false, out _));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var peer = await socket.AcceptTcpClientAsync(timeout.Token);
        var stream = peer.GetStream();
        await stream.ReadExactlyAsync(new byte[24], timeout.Token);
        await stream.WriteAsync(new byte[32], timeout.Token);
        Assert.Equal(LaunchStatus.Blocked, await second);
        Assert.Equal(0, await stream.ReadAsync(new byte[256], timeout.Token));
    }

    [Fact]
    public async Task KotlinReceivesOnlyPublicCanonicalLinksWhilePrivateInvitesRemainInPreview()
    {
        using var held = Hold(Kotlin);
        using var socket = Endpoint(Kotlin);
        AppLink[] links = [AppLink.Parse("nuvio://downloads?token=test")!, AppLink.Parse("nuvio://movie/tt123?token=test")!];
        var launch = Task.Run(() => DesktopInstance.Start(Preview, Kotlin, links, _ => false, out _));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var peer = await socket.AcceptTcpClientAsync(timeout.Token);
        using var reader = new StreamReader(peer.GetStream(), Encoding.UTF8, leaveOpen: true);
        foreach (string expected in new[] { "TOKEN " + new string('a', 48), "FOCUS", "URL nuvio://downloads",
                     "URL nuvio://details/movie/tt123", "END" })
            Assert.Equal(expected, await reader.ReadLineAsync(timeout.Token));
        await peer.GetStream().WriteAsync("OK\n"u8.ToArray(), timeout.Token);
        Assert.Equal(LaunchStatus.Forwarded, await launch);

        foreach (var item in new[] { "stremio://example.invalid/private/manifest.json", "nuvio://party/abc123",
                     "nuvio://series/opaque", "nuvio://movie/tmdb:secret" })
        {
            Assert.Equal(LaunchStatus.Primary, DesktopInstance.Start(Preview, Kotlin,
                [AppLink.Parse(item)!], _ => false, out var preview));
            preview!.Dispose();
            Assert.False(socket.Pending());
        }
    }

    [Fact]
    public void UnreachableOwnerNeverCreatesAnotherWriter()
    {
        using var held = Hold(Preview);
        Assert.Equal(LaunchStatus.Blocked, DesktopInstance.Start(Preview, null, [], _ => false, out var another));
        Assert.Null(another);
    }

    private static FileStream Hold(string directory)
    {
        Directory.CreateDirectory(directory);
        var handle = File.Open(Path.Combine(directory, "instance.lock"), FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        handle.Lock(0, long.MaxValue);
        return handle;
    }

    private static TcpListener Endpoint(string directory)
    {
        var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        File.WriteAllText(Path.Combine(directory, "instance.ipc"),
            $"{((IPEndPoint)socket.LocalEndpoint).Port}\n{new string('a', 48)}\n");
        return socket;
    }
}

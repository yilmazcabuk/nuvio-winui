using System.Net;
using System.Net.Sockets;
using System.Text;
using Nuvio.Windows.Artwork;

namespace Nuvio.Tests.Artwork;

public sealed class ProfileArtworkTests : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource timeout = new(TimeSpan.FromSeconds(8));
    private string Server => $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/base";
    private const string Avatar = "/v1/storage/avatars/sky/ember.png";
    private const string Background = "/v1/storage/membership-profile-backgrounds/sky/eclipse.jpg?v=1";

    public ProfileArtworkTests() => listener.Start();

    [Theory]
    [InlineData(Avatar)]
    [InlineData(Background)]
    public async Task PublicBuiltInsUseTheSelectedServerWithoutCredentials(string path)
    {
        var request = RespondAsync("200 OK");
        using var picture = await CoverSource.OpenBuiltInAsync(Server, Server + path, timeout.Token);
        Assert.NotNull(picture);
        Assert.True(picture.CanSeek);
        Assert.Equal(3, picture.Length);
        var headers = await request;
        Assert.StartsWith($"GET /base{path} HTTP/", headers);
        Assert.DoesNotContain("Authorization:", headers, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Cookie:", headers, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OrdinaryArtworkCannotReuseTheNativeLoopbackException()
    {
        var request = RespondAsync("200 OK");
        using var picture = await CoverSource.OpenBuiltInAsync(Server, Server + Avatar, timeout.Token);
        Assert.NotNull(picture);
        await request;
        Assert.Null(await CoverSource.OpenPictureAsync(Server + Avatar, timeout.Token));
        Assert.Null(await CoverSource.OpenBuiltInAsync(Server + "-other", Server + Avatar, timeout.Token));
        Assert.Null(await CoverSource.OpenBuiltInAsync(Server.Replace("/base", ""), Server + Avatar, timeout.Token));
        Assert.Null(await CoverSource.OpenBuiltInAsync("http://localhost:1/base", Server + Avatar, timeout.Token));
        using var other = new TcpListener(IPAddress.Loopback, 0);
        other.Start();
        var port = ((IPEndPoint)other.LocalEndpoint).Port;
        Assert.Null(await CoverSource.OpenBuiltInAsync(Server, $"http://127.0.0.1:{port}/base{Avatar}", timeout.Token));
        Assert.False(other.Pending());
        Assert.False(listener.Pending());
    }

    [Theory]
    [InlineData("-other" + Avatar)]
    [InlineData("/../base" + Avatar)]
    [InlineData("/v1/storage/avatars/sky/unknown.png")]
    [InlineData("/v1/storage/avatars/sky/%65mber.png")]
    [InlineData("/v1/storage/private/sky/ember.png")]
    [InlineData(Avatar + "?v=2&token=hidden")]
    [InlineData(Background + "#part")]
    [InlineData(Avatar + "/anything")]
    public async Task RejectsUnknownAssetsBeforeTransport(string path)
    {
        Assert.Null(await CoverSource.OpenBuiltInAsync(Server, Server + path, timeout.Token));
        Assert.False(listener.Pending());
    }

    [Fact]
    public async Task RedirectCannotWidenTheAllowedPath()
    {
        var request = RespondAsync("302 Found", $"Location: {Server}/private\r\n");
        Assert.Null(await CoverSource.OpenBuiltInAsync(Server, Server + Avatar, timeout.Token));
        await request;
        Assert.False(listener.Pending());
    }

    private async Task<string> RespondAsync(string status, string extra = "")
    {
        using var client = await listener.AcceptTcpClientAsync(timeout.Token);
        await using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        var headers = new StringBuilder();
        while (await reader.ReadLineAsync(timeout.Token) is { Length: > 0 } line) headers.AppendLine(line);
        var response = $"HTTP/1.1 {status}\r\n{extra}Content-Length: 3\r\nConnection: close\r\n\r\nabc";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(response), timeout.Token);
        return headers.ToString();
    }

    public void Dispose()
    {
        listener.Stop();
        timeout.Dispose();
    }
}

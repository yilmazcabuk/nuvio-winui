using System.Net;
using System.Net.Sockets;
using System.Text;
using Nuvio.Application.Downloads;
using Nuvio.Domain.Downloads;
using Nuvio.Domain.Usenet;
using Nuvio.Infrastructure.Downloads;

namespace Nuvio.Tests.Usenet;

public sealed class UsenetTests
{
    [Fact]
    public void FallbackHonorsSelectionAndOnlyAdvancesToFiveDistinctUsableReleases()
    {
        var choices = Enumerable.Range(1,11).Select(i => new UsenetRelease($"Video {i}",$"link{i}",Failed:i==6)).ToList();
        choices.Insert(4, choices[3] with { Name = "Same video, different label" });
        var source = new UsenetSource(new("news.invalid",563,true), choices.ToArray(), 3, true);
        Assert.Equal(["link4","link5","link7","link8","link9","link10"],source.Attempts().Select(item=>item.Url));
        Assert.Single((source with {AllowFallback = false}).Attempts());
        var ranked = UsenetSource.Rank([new("Film 2160p","a", Failed:true), new("Film 1080p","b"),
            new("Video 720p","c",Available:true),new("Film 2160p","d")]);
        Assert.Equal(["c","d","b","a"],ranked.Select(item=>item.Url));
    }

    [Fact]
    public async Task RejectsCredentialsOnPlaintextRemoteOrInjectedCommands()
    {
        var root = Directory.CreateTempSubdirectory();
        var queue = Open(root);
        try
        {
            foreach (var server in new NewsServer[] { new("news.invalid",119,false), new("news.invalid",563,true,"abc\r\nQUIT") })
                await Assert.ThrowsAsync<DownloadException>(() => queue.AddUsenetAsync("Video",
                    new(server, [new("release","https://fixture.invalid/file.nzb")])));
            Assert.Empty(await queue.ListAsync());
        }
        finally { await queue.StopAsync(); root.Delete(true); }
    }

    private static DownloadQueue Open(DirectoryInfo root) => TransferServices.Create(root.FullName,1,b=>b,b=>b);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeNntpChecksSegmentsAndRestartsAtTheNextArticle(bool corrupt)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var ct = timeout.Token;
        var root = Directory.CreateTempSubdirectory();
        var media = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory,"Fixtures","resume.mp4"),ct);
        using var server = new TcpListener(IPAddress.Loopback,0);
        using var index = new TcpListener(IPAddress.Loopback,0);
        server.Start();
        index.Start();
        var address = $"http://127.0.0.1:{((IPEndPoint)index.LocalEndpoint).Port}";
        var provider = new NewsServer("127.0.0.1",((IPEndPoint)server.LocalEndpoint).Port,false);
        var source = new UsenetSource(provider,[new("bad",address+"/invalid.nzb"),new("good",address+"/good.nzb")],
            AllowFallback:true);
        var progress = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task ServeAsync(bool resuming)
        {
            var xml = "<nzb><file subject='&quot;clip.mp4&quot;'><segments><segment number='2'>second@fixture</segment>"+
                "<segment number='1'>first@fixture</segment></segments></file></nzb>";
            foreach (var file in new[] {"invalid","good"})
            {
                using var socket = await index.AcceptTcpClientAsync(ct);
                var channel = socket.GetStream();
                using var reader = new StreamReader(channel,leaveOpen:true);
                Assert.StartsWith($"GET /{file}.nzb ", await reader.ReadLineAsync(ct));
                while (await reader.ReadLineAsync(ct) is {Length: >0}) { }
                var body = file=="good" ? xml : "<nzb/>";
                await channel.WriteAsync(Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"),ct);
            }
            using var peer = await server.AcceptTcpClientAsync(ct);
            var transport = peer.GetStream();
            using var commands = new StreamReader(transport,leaveOpen:true);
            await transport.WriteAsync("200 fixture\r\n"u8.ToArray(),ct);
            if (!resuming)
            {
                Assert.Equal("BODY <first@fixture>",await commands.ReadLineAsync(ct));
                await transport.WriteAsync(Article(media,0,1000,false),ct);
            }
            Assert.Equal("BODY <second@fixture>",await commands.ReadLineAsync(ct));
            if (!resuming)
            {
                progress.TrySetResult();
                Assert.Null(await commands.ReadLineAsync(ct));
            }
            else await transport.WriteAsync(Article(media,1000,media.Length,corrupt),ct);
        }
        var queue = Open(root);
        try
        {
            var serving = ServeAsync(false);
            await queue.AddUsenetAsync("Movie",source,ct);
            await progress.Task.WaitAsync(ct);
            await queue.StopAsync();
            await serving;
            queue = Open(root);
            var checkpoint = Assert.Single(await queue.ListAsync(ct));
            Assert.Equal(1000,checkpoint.Bytes);
            var completing = ServeAsync(true);
            await queue.ResumeAsync(checkpoint.Id,ct);
            await completing;
            while (Assert.Single(await queue.ListAsync(ct)).CanPause) await Task.Delay(20,ct);
            var item = Assert.Single(await queue.ListAsync(ct));
            Assert.Equal(corrupt ? DownloadStatus.Failed : DownloadStatus.Completed,item.Status);
            var path = Directory.GetFiles(root.FullName,"*.mp4",SearchOption.AllDirectories).Single();
            Assert.Equal(corrupt ? media[..1000] : media,await File.ReadAllBytesAsync(path,ct));
        }
        finally { await queue.StopAsync(); root.Delete(true); }
    }

    private static byte[] Article(byte[] media,int begin,int end,bool corrupt)
    {
        var payload = new StringBuilder($"222 article\r\n=ybegin part={(begin==0?1:2)} line=128 size={media.Length} name=clip.mp4\r\n=ypart begin={begin+1} end={end}\r\n");
        uint crc = uint.MaxValue;
        var col = 0;
        foreach(var value in media[begin..end])
        {
            if (col >= 128) {payload.Append("\r\n"); col=0;}
            crc ^= value;
            for(int bit=0; bit<8;bit++) crc = (crc & 1)==0 ? crc>>1 : (crc>>1)^0xedb88320u;
            var coded = unchecked((byte)(value+42));
            if (coded is 0 or 10 or 13 or 61) {payload.Append('='); coded+=64; col++;}
            if (coded==46 && col==0) payload.Append('.');
            payload.Append((char)coded);
            col++;
        }
        payload.Append($"\r\n=yend size={end-begin} pcrc32={(corrupt ? crc : ~crc):x8}\r\n.\r\n");
        return Encoding.Latin1.GetBytes(payload.ToString());
    }
}

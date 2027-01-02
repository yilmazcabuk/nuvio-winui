using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using MonoTorrent;
using MonoTorrent.Client;
using MonoTorrent.Streaming;
using Nuvio.Application.Downloads;
using Nuvio.Application.Torrents;
using Nuvio.Domain.Downloads;
using Nuvio.Domain.Torrents;
using Nuvio.Infrastructure.Downloads;

namespace Nuvio.Infrastructure.Torrents;

/// <summary>One bounded engine per session. No UPnP, DHT bootstrap, incoming peer listener or LAN discovery.</summary>
public sealed class TorrentEngine : ITorrentEngine
{
    private readonly string root;
    private readonly HttpClient client;
    public DownloadKind Kind => DownloadKind.Torrent;

    public TorrentEngine(string directory, HttpMessageHandler? handler = null)
    {
        root = Path.GetFullPath(directory);
        client = new(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 4 * 1024 * 1024
        };
    }

    public string Encode(TorrentSource source) => JsonSerializer.Serialize(source);
    public void Validate(string source) => Validate(Decode(source));

    private static TorrentSource Decode(string source) =>
        JsonSerializer.Deserialize<TorrentSource>(source) ?? throw Unsupported();

    private static void Validate(TorrentSource source)
    {
        if (source.FileIndex is < 0 || source.LoopbackPeer is <= 0 or > 65535 ||
            string.IsNullOrWhiteSpace(source.Address) || source.Address.Length > 8192)
            throw Unsupported();
        if (source.Address.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase))
        {
            if (!MagnetLink.TryParse(source.Address, out var magnet) || magnet.Webseeds.Count != 0 ||
                magnet.AnnounceUrls.Count == 0 || !magnet.AnnounceUrls.All(TrackerAllowed)) throw Unsupported();
        }
        else if (!Uri.TryCreate(source.Address, UriKind.Absolute, out var url) ||
                 !url.AbsolutePath.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase) ||
                 url.UserInfo.Length != 0 || source.Address.Contains('\\') || url.Fragment.Length != 0 ||
                 !(url.Scheme == "https" || url.Scheme == "http" && url.IsLoopback)) throw Unsupported();
    }

    private static DownloadException Unsupported() =>
        new("Choose a .torrent URL or magnet with supported trackers.", DownloadInput.TorrentLink);

    private static bool TrackerAllowed(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.UserInfo.Length == 0 && uri.Host.Length > 0 && uri.Fragment.Length == 0 &&
        (uri.Scheme is "https" or "udp" || uri.Scheme == "http" && uri.IsLoopback);

    private static bool SafeName(string value) => value.Length is > 0 and < 200 &&
        !value.EndsWith('.') && !value.EndsWith(' ') && value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private async Task<Session> ConnectAsync(TorrentSource source, CancellationToken ct)
    {
        Validate(source);
        Session session;
        try { session = new Session(root); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            throw new DownloadException("The local torrent engine could not start.");
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(55));
        try
        {
            var token = deadline.Token;
            var address = source.Address;
            var bytes = address.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase)
                ? await session.Engine.DownloadMetadataAsync(MagnetLink.Parse(address), token).ConfigureAwait(false)
                : await client.GetByteArrayAsync(address, token).ConfigureAwait(false);
            if (bytes.Length > 4 * 1024 * 1024 || !Torrent.TryLoad(bytes.Span, out var torrent) ||
                !SafeName(torrent.Name) || torrent.HttpSeeds.Count > 0 ||
                torrent.AnnounceUrls.Any(tier => !tier.All(TrackerAllowed)) ||
                torrent.Files.Count is 0 or > 4096 || torrent.Files.Any(f =>
                    f.Path.Length > 512 || f.Path.Split('/', '\\').Any(n => !SafeName(n))))
                throw Unsupported();
            if (source.LoopbackPeer == null && torrent.AnnounceUrls.Count == 0) throw Unsupported();
            var selected = source.Select(torrent.Files.Select(f =>
                new Domain.Torrents.TorrentFile(Path.GetFileName(f.Path), f.Length)).ToArray());
            if (selected < 0) throw new DownloadException("Choose a video file from this torrent.");
            var manager = await session.Engine.AddStreamingAsync(torrent, session.Directory,
                new TorrentSettingsBuilder { AllowDht = false, AllowPeerExchange = false }.ToSettings()).ConfigureAwait(false);
            var file = manager.Files[selected];
            foreach (var candidate in manager.Files)
                if (candidate != file) await manager.SetFilePriorityAsync(candidate, Priority.DoNotDownload).ConfigureAwait(false);
            await manager.StartAsync().ConfigureAwait(false);
            if (source.LoopbackPeer is int port)
                await manager.AddPeerAsync(new PeerInfo(new Uri($"ipv4://127.0.0.1:{port}"))).ConfigureAwait(false);
            session.Manager = manager;
            session.File = file;
            session.Identity = $"{torrent.InfoHashes.V1OrV2.ToHex()}:{selected}";
            token.ThrowIfCancellationRequested();
            return session;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            await session.DisposeAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (e is DownloadException) throw;
            throw new DownloadException("Could not open this torrent. Check the link or available peers.");
        }
    }

    public async Task<ITorrentPlayback> OpenAsync(TorrentSource source, CancellationToken ct)
    {
        var session = await ConnectAsync(source, ct).ConfigureAwait(false);
        try
        {
            session.Stream = await session.Manager.StreamProvider!.CreateHttpStreamAsync(session.File, false, ct)
                .ConfigureAwait(false);
            return session;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            await session.DisposeAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            throw new DownloadException("Could not open the local stream.");
        }
    }

    public async Task<long> TransferAsync(DownloadRecord record, Func<DownloadCheckpoint, Task> checkpoint,
        CancellationToken ct)
    {
        await using var session = await ConnectAsync(Decode(record.Source), ct).ConfigureAwait(false);
        await using var input = await session.Manager.StreamProvider!.CreateStreamAsync(session.File, false, ct)
            .ConfigureAwait(false);
        var path = Path.Combine(root, $"{record.Item.Id:N}.mp4");
        if (new FileInfo(path).LinkTarget != null) throw new DownloadException("A linked download cannot be used.");
        await using var output = new FileStream(path, FileMode.OpenOrCreate,
            FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous);
        var length = session.File.Length;
        var start = session.Identity == record.Validator && record.Item.Bytes <= output.Length &&
            record.Item.Total == length ? record.Item.Bytes : 0;
        output.SetLength(start);
        output.Position = input.Position = start;
        async Task Publish()
        {
            await output.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            await checkpoint(new(output.Position, length, session.Identity)).ConfigureAwait(false);
        }
        await Publish().ConfigureAwait(false);
        var last = Environment.TickCount64;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var buffer = new byte[128 * 1024];
        try
        {
            while (output.Position < length)
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(60));
                int count = await input.ReadAsync(buffer, 0, buffer.Length, deadline.Token).ConfigureAwait(false);
                if (count <= 0 || count > length - output.Position) throw new EndOfStreamException();
                await output.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
                if (Environment.TickCount64 - last < 500) continue;
                await Publish().ConfigureAwait(false);
                last = Environment.TickCount64;
            }
        }
        finally { await Publish().ConfigureAwait(false); }
        return output.Position;
    }

    public void Dispose() => client.Dispose();

    private sealed class Session : ITorrentPlayback
    {
        public ClientEngine Engine { get; }
        public string Directory { get; }
        public TorrentManager Manager { get; set; } = null!;
        public ITorrentManagerFile File { get; set; } = null!;
        public string Identity { get; set; } = "";
        public IHttpStream? Stream { get; set; }
        public string LocalUrl => Stream!.FullUri;

        public Session(string root)
        {
            Directory = Path.Combine(root, $"pieces-{Guid.NewGuid():N}");
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            Engine = new ClientEngine(new EngineSettingsBuilder
            {
                AllowLocalPeerDiscovery = false, AllowPortForwarding = false,
                DhtEndPoint = null, ListenEndPoints = [], AutoSaveLoadFastResume = false,
                AutoSaveLoadDhtCache = false, AutoSaveLoadMagnetLinkMetadata = false,
                CacheDirectory = Path.Combine(Directory, "cache"),
                HttpStreamingPrefix = $"http://127.0.0.1:{port}/"
            }.ToSettings());
        }

        public async ValueTask DisposeAsync()
        {
            Stream?.Dispose();
            try { await Engine.StopAllAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
            finally
            {
                Engine.Dispose();
                try { System.IO.Directory.Delete(Directory, recursive: true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Nuvio.Windows.Integration;

public enum LaunchStatus { Primary, Forwarded, Blocked }

/// <summary>Holds the preview profile's byte-range lock until every writer has stopped.</summary>
public sealed class DesktopInstance : IDisposable
{
    public static string? LegacyDirectory(bool sandbox)
    {
        if (sandbox) return null;
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return string.IsNullOrWhiteSpace(roaming) ? null : Path.Combine(roaming, "Nuvio");
    }

    private static readonly UTF8Encoding Encoding = new(false, true);
    private static readonly TimeSpan Deadline = TimeSpan.FromMilliseconds(1500);
    private readonly FileStream file;
    private readonly TcpListener listener;
    private readonly string ipc;
    private readonly string token;
    private readonly Func<IReadOnlyList<AppLink>, bool> activate;
    private readonly CancellationTokenSource stop = new();
    private int disposed;

    private DesktopInstance(FileStream file, string ipc, Func<IReadOnlyList<AppLink>, bool> activate)
    {
        this.file = file;
        this.ipc = ipc;
        this.activate = activate;
        token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        listener = new(IPAddress.Loopback, 0);
        try
        {
            listener.Start(16);
            var pending = ipc + "." + Guid.NewGuid().ToString("N");
            try
            {
                using (var output = File.Open(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    output.Write(Encoding.GetBytes($"{((IPEndPoint)listener.LocalEndpoint).Port}\n{token}\n"));
                File.Move(pending, ipc, true);
            }
            finally { File.Delete(pending); }
            _ = ListenAsync(stop.Token);
        }
        catch
        {
            listener.Stop();
            throw;
        }
    }

    public static LaunchStatus Start(string directory, string? legacyDirectory, IReadOnlyList<AppLink> links,
        Func<IReadOnlyList<AppLink>, bool> activate, out DesktopInstance? primary)
    {
        primary = null;
        FileStream? owner = null;
        try
        {
            Directory.CreateDirectory(directory);
            var ipc = Path.Combine(directory, "instance.ipc");
            owner = TryLock(directory, create: true);
            if (owner == null)
                return Forward(ipc, links.Select(link => link.Wire).ToArray(), legacy: false);
            if (legacyDirectory != null && links.Count > 0 && File.Exists(Path.Combine(legacyDirectory, "instance.lock")))
            {
                var safe = links.Select(link => link.PublicLegacyUrl()).OfType<string>().ToArray();
                if (safe.Length == links.Count)
                {
                    using var probe = TryLock(legacyDirectory, create: false);
                    if (probe == null) return Forward(Path.Combine(legacyDirectory, "instance.ipc"), safe, legacy: true);
                }
            }
            primary = new DesktopInstance(owner, ipc, activate);
            owner = null;
            return LaunchStatus.Primary;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SocketException)
        {
            return LaunchStatus.Blocked;
        }
        finally { owner?.Dispose(); }
    }

    private static FileStream? TryLock(string directory, bool create)
    {
        if (OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        string path = Path.Combine(directory, "instance.lock");
        if (File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Unexpected instance lock.");
        FileStream? stream = null;
        try
        {
            stream = File.Open(path, create ? FileMode.OpenOrCreate : FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            stream.Lock(0, long.MaxValue);
            return stream;
        }
        catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33)
        {
            stream?.Dispose();
            return null;
        }
        catch
        {
            stream?.Dispose();
            throw;
        }
    }

    private static LaunchStatus Forward(string path, string[] urls, bool legacy)
    {
        if (urls.Length > 8 || urls.Sum(url => url.Length) > 16384) return LaunchStatus.Blocked;
        // A simultaneous launch can see the lock just before the owner publishes its endpoint.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length is > 0 and < 128 && !info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    var lines = File.ReadAllLines(path, Encoding);
                    if (lines is [var number, var secret] && int.TryParse(number, out int port) && port is >= 1024 and <= 65535 &&
                        secret.Length == 48 && secret.All(char.IsAsciiHexDigit))
                        return SendAsync(port, secret, urls, legacy).GetAwaiter().GetResult() ? LaunchStatus.Forwarded : LaunchStatus.Blocked;
                }
            }
            catch (Exception error) when (error is IOException or SocketException or DecoderFallbackException) { }
            catch (OperationCanceledException) { return LaunchStatus.Blocked; }
            Thread.Sleep(40);
        }
        return LaunchStatus.Blocked;
    }

    private static async Task<bool> SendAsync(int port, string secret, string[] urls, bool legacy)
    {
        using var timeout = new CancellationTokenSource(Deadline);
        var ct = timeout.Token;
        using var client = new TcpClient(AddressFamily.InterNetwork);
        await client.ConnectAsync(IPAddress.Loopback, port, ct).ConfigureAwait(false);
        var stream = client.GetStream();
        // The lock may outlive the published socket during a restart. Require proof of the WinUI
        // endpoint secret before sending a private invite or configured manifest to a reused port.
        if (!legacy)
        {
            var challenge = RandomNumberGenerator.GetBytes(24);
            await stream.WriteAsync(challenge, ct).ConfigureAwait(false);
            var proof = new byte[32];
            await stream.ReadExactlyAsync(proof, ct).ConfigureAwait(false);
            if (!CryptographicOperations.FixedTimeEquals(proof, HMACSHA256.HashData(Encoding.GetBytes(secret), challenge)))
                return false;
        }
        var packet = $"TOKEN {secret}\nFOCUS\n" + string.Concat(urls.Select(url => $"URL {url}\n")) + "END\n";
        await stream.WriteAsync(Encoding.GetBytes(packet), ct).ConfigureAwait(false);
        byte[] reply = new byte[3];
        try { await stream.ReadExactlyAsync(reply, ct).ConfigureAwait(false); }
        catch (IOException) { return false; } // Never replay a possibly accepted navigation.
        return reply.AsSpan().SequenceEqual("OK\n"u8);
    }

    private async Task ListenAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var peer = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(Deadline);
                var stream = peer.GetStream();
                var challenge = new byte[24];
                await stream.ReadExactlyAsync(challenge, timeout.Token).ConfigureAwait(false);
                await stream.WriteAsync(HMACSHA256.HashData(Encoding.GetBytes(token), challenge), timeout.Token).ConfigureAwait(false);
                var commands = await ReadAsync(stream, timeout.Token).ConfigureAwait(false);
                var accepted = commands != null && !ct.IsCancellationRequested && activate(commands);
                await stream.WriteAsync(accepted ? "OK\n"u8.ToArray() : "ERR\n"u8.ToArray(), timeout.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or SocketException or OperationCanceledException or
                ObjectDisposedException or DecoderFallbackException or InvalidOperationException) { }
        }
    }

    private async Task<IReadOnlyList<AppLink>?> ReadAsync(Stream stream, CancellationToken ct)
    {
        using var reader = new StreamReader(stream, Encoding, false, 512, leaveOpen: true);
        var pending = new StringBuilder();
        var commands = new List<AppLink>();
        char[] buffer = new char[512];
        int lines = 0, total = 0;
        while (true)
        {
            int count = await reader.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
            if (count == 0 || (total += count) > 16512) return null;
            for (int i = 0; i < count; i++)
            {
                if (buffer[i] != '\n')
                {
                    if (pending.Length > 4100) return null;
                    pending.Append(buffer[i]);
                    continue;
                }
                var line = pending.ToString().TrimEnd('\r');
                pending.Clear();
                if (lines++ == 0)
                {
                    if (line != "TOKEN " + token) return null;
                }
                else if (line == "END") return commands;
                else if (line == "FOCUS") continue;
                else if (line.StartsWith("URL ", StringComparison.Ordinal) &&
                         commands.Count < 8 && AppLink.Parse(line[4..]) is { } link) commands.Add(link);
                else return null;
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stop.Cancel();
        listener.Stop();
        try { File.Delete(ipc); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        finally { file.Dispose(); }
    }
}

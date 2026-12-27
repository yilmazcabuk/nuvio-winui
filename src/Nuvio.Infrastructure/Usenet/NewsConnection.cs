using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using Nuvio.Application.Downloads;
using Nuvio.Domain.Usenet;

namespace Nuvio.Infrastructure.Usenet;

internal sealed class NewsConnection : IDisposable
{
    private readonly TcpClient client = new();
    private Stream stream = null!;
    private readonly byte[] incoming = new byte[16384];
    private readonly byte[] line = new byte[4096];
    private int cursor, available;

    public async Task ConnectAsync(NewsServer server, CancellationToken ct)
    {
        await client.ConnectAsync(server.Host, server.Port, ct).ConfigureAwait(false);
        stream = client.GetStream();
        if (server.Tls)
        {
            var tls = new SslStream(stream);
            stream = tls;
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = server.Host }, ct)
                .ConfigureAwait(false);
        }
        if (await StatusAsync(ct).ConfigureAwait(false) is not (200 or 201))
            throw new DownloadException("The news server rejected this connection.");
        if (server.User.Length == 0) return;
        var status = await CommandAsync("AUTHINFO USER " + server.User, ct).ConfigureAwait(false);
        if (status == 381) status = await CommandAsync("AUTHINFO PASS " + server.Password, ct).ConfigureAwait(false);
        if (status != 281) throw new DownloadException("News server sign-in failed.");
    }

    private async Task<int> CommandAsync(string request, CancellationToken ct)
    {
        await stream.WriteAsync(Encoding.UTF8.GetBytes(request + "\r\n"), ct).ConfigureAwait(false);
        return await StatusAsync(ct).ConfigureAwait(false);
    }

    private async Task<int> StatusAsync(CancellationToken ct)
    {
        var status = await LineAsync(ct).ConfigureAwait(false);
        return status.Length >= 3 && int.TryParse(status.AsSpan(0,3),out var number) ? number : 0;
    }

    private async ValueTask<string> LineAsync(CancellationToken ct)
    {
        var count = 0;
        while (true)
        {
            if (cursor == available)
            {
                cursor = 0;
                available = await stream.ReadAsync(incoming,ct).ConfigureAwait(false);
                if (available == 0) throw new EndOfStreamException();
            }
            var ch = incoming[cursor++];
            if (ch == '\n') return Encoding.Latin1.GetString(line,0,count > 0 && line[count-1] == '\r' ? count-1 : count);
            if (count >= line.Length) throw new InvalidDataException();
            line[count++] = ch;
        }
    }

    // Validate each bounded yEnc article before any of its bytes become a resumable checkpoint.
    public async Task<(ReadOnlyMemory<byte> Data,long Total)> SegmentAsync(string id, long offset, CancellationToken ct)
    {
        var status = await CommandAsync($"BODY <{id}>",ct).ConfigureAwait(false);
        if (status is 423 or 430) throw new InvalidDataException();
        if (status != 222) throw new DownloadException("The news server could not provide this article.");
        var begin = await LineAsync(ct).ConfigureAwait(false);
        if (!begin.StartsWith("=ybegin ", StringComparison.Ordinal)) throw new InvalidDataException();
        long total = Number(begin,"size");
        var multipart = Field(begin,"part") != null;
        long expected = total;
        if (multipart)
        {
            var part = await LineAsync(ct).ConfigureAwait(false);
            if (!part.StartsWith("=ypart ", StringComparison.Ordinal) || Number(part,"begin") != offset+1)
                throw new InvalidDataException();
            expected = Number(part,"end") - offset;
        }
        if (expected is <= 0 or > 8 * 1024 * 1024 || offset > total - expected) throw new InvalidDataException();
        var bytes = new byte[expected];
        int written = 0;
        uint crc = uint.MaxValue;
        while (true)
        {
            var value = await LineAsync(ct).ConfigureAwait(false);
            if (value.StartsWith("=yend ", StringComparison.Ordinal))
            {
                var checksum = Field(value,multipart ? "pcrc32" : "crc32");
                if (written != expected || Number(value,"size") != written ||
                    !string.Equals(checksum,(~crc).ToString("x8"),StringComparison.OrdinalIgnoreCase) ||
                    await LineAsync(ct).ConfigureAwait(false) != ".") throw new InvalidDataException();
                return (bytes,total);
            }
            if (value is "." or "") throw new InvalidDataException();
            for(int i = value.StartsWith("..",StringComparison.Ordinal) ? 1 : 0; i < value.Length; i++)
            {
                int encoded = value[i];
                if (encoded == '=')
                {
                    if (++i >= value.Length) throw new InvalidDataException();
                    encoded = value[i]-64;
                }
                if (written >= bytes.Length) throw new InvalidDataException();
                var decoded = bytes[written++] = unchecked((byte)(encoded-42));
                crc = Crc[(crc^decoded)&255] ^ (crc >> 8);
            }
        }
    }

    private static readonly uint[] Crc = Enumerable.Range(0,256).Select(i =>
    {
        var value = (uint)i;
        for (int bit=0; bit<8; bit++) value = (value >> 1) ^ ((value & 1) == 1 ? 0xedb88320u : 0);
        return value;
    }).ToArray();

    private static long Number(string line, string key) => long.TryParse(Field(line,key),out var n) && n > 0
        ? n : throw new InvalidDataException();

    private static string? Field(string line,string key) => line.Split(' ')
        .FirstOrDefault(part => part.StartsWith(key + "=",StringComparison.Ordinal))?[(key.Length+1)..];

    public void Dispose()
    {
        stream?.Dispose();
        client.Dispose();
    }
}

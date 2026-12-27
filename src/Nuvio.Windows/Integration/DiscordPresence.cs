using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace Nuvio.Windows.Integration;

/// <summary>One optional local Discord connection per consenting profile.
/// Only the latest state is retained while the desktop client is unavailable.</summary>
public sealed class DiscordPresence : IAsyncDisposable
{
    private readonly string applicationId;
    private readonly TimeProvider clock;
    private readonly Func<CancellationToken, Task<Stream>> open;
    private readonly CancellationTokenSource stop = new();
    private readonly Task worker;
    private readonly Channel<PlaybackActivity> updates = Channel.CreateBounded<PlaybackActivity>(
        new BoundedChannelOptions(1) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });

    public DiscordPresence(string applicationId, TimeProvider clock, Func<CancellationToken, Task<Stream>>? open = null)
    {
        if (!WindowsPreferences.IsApplicationId(applicationId)) throw new ArgumentException("Invalid Discord application ID.");
        this.applicationId = applicationId;
        this.clock = clock;
        this.open = open ?? OpenPipe;
        worker = Task.Run(() => PublishAsync(stop.Token));
    }

    public void Update(PlaybackActivity activity) => updates.Writer.TryWrite(activity);

    private static async Task<Stream> OpenPipe(CancellationToken ct)
    {
        for (int i = 0; i < 10; i++)
        {
            var pipe = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                System.Security.Principal.TokenImpersonationLevel.Identification);
            try
            {
                await pipe.ConnectAsync(60, ct).ConfigureAwait(false);
                return pipe;
            }
            catch (Exception error) when (error is TimeoutException or IOException or UnauthorizedAccessException)
            {
                pipe.Dispose();
            }
            catch
            {
                pipe.Dispose();
                throw;
            }
        }
        throw new IOException("No local Discord client.");
    }

    private async Task PublishAsync(CancellationToken ct)
    {
        var channel = updates.Reader;
        try
        {
            var latest = await channel.ReadAsync(ct).ConfigureAwait(false);
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await using var stream = await open(ct).ConfigureAwait(false);
                    await using var connection = new DiscordPipe(stream);
                    await connection.HandshakeAsync(applicationId, ct).ConfigureAwait(false);
                    using var interrupted = CancellationTokenSource.CreateLinkedTokenSource(ct, connection.Closed);
                    PlaybackActivity? previous = null;
                    long previousStart = 0;
                    while (!interrupted.IsCancellationRequested)
                    {
                        while (channel.TryRead(out var newer)) latest = newer;
                        long start = clock.GetUtcNow().ToUnixTimeSeconds() - latest.Position;
                        // A running clock should not cause traffic. Rebase only after a real seek.
                        if (previous == null || previous with { Position = latest.Position } != latest ||
                            latest.Playing && Math.Abs(start - previousStart) > 2)
                        {
                            await connection.SetAsync(latest, start, ct).ConfigureAwait(false);
                            previousStart = start;
                            previous = latest;
                        }
                        latest = await channel.ReadAsync(interrupted.Token).ConfigureAwait(false);
                    }
                }
                catch (Exception error) when (error is OperationCanceledException or IOException or InvalidDataException or
                    UnauthorizedAccessException or TimeoutException or JsonException or InvalidOperationException) { }
                if (!ct.IsCancellationRequested)
                    await Task.Delay(TimeSpan.FromSeconds(15), clock, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync().ConfigureAwait(false);
        await worker.ConfigureAwait(false);
    }
}

internal sealed class DiscordPipe : IAsyncDisposable
{
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private readonly Stream stream;
    private readonly CancellationTokenSource closed = new();
    private readonly SemaphoreSlim writing = new(1);
    private readonly Channel<JsonElement> replies = Channel.CreateBounded<JsonElement>(8);
    private readonly Task reader;
    private bool connected;
    public CancellationToken Closed => closed.Token;

    public DiscordPipe(Stream stream)
    {
        this.stream = stream;
        reader = ReadAsync();
    }

    private async Task ReadAsync()
    {
        try
        {
            var header = new byte[8];
            while (!closed.IsCancellationRequested)
            {
                await stream.ReadExactlyAsync(header, closed.Token).ConfigureAwait(false);
                int opcode = BinaryPrimitives.ReadInt32LittleEndian(header);
                int length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
                if (length is < 0 or > 1_048_576 || opcode is not (1 or 3 or 4)) break;
                var data = new byte[length];
                await stream.ReadExactlyAsync(data, closed.Token).ConfigureAwait(false);
                if (opcode == 3) await SendAsync(4, data, closed.Token).ConfigureAwait(false);
                else if (opcode == 1 && !replies.Writer.TryWrite(JsonSerializer.Deserialize<JsonElement>(data))) break;
            }
        }
        catch (Exception error) when (error is IOException or JsonException or InvalidOperationException or OperationCanceledException) { }
        finally { closed.Cancel(); }
    }

    private async Task SendAsync(int opcode, byte[] data, CancellationToken ct)
    {
        var packet = new byte[data.Length + 8];
        BinaryPrimitives.WriteInt32LittleEndian(packet, opcode);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4), data.Length);
        data.CopyTo(packet, 8);
        await writing.WaitAsync(ct).ConfigureAwait(false);
        try { await stream.WriteAsync(packet, ct).ConfigureAwait(false); }
        finally { writing.Release(); }
    }

    public async Task HandshakeAsync(string applicationId, CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct, Closed);
        budget.CancelAfter(2000);
        await SendAsync(0, JsonSerializer.SerializeToUtf8Bytes(new { v = 1, client_id = applicationId }), budget.Token)
            .ConfigureAwait(false);
        var reply = await replies.Reader.ReadAsync(budget.Token).ConfigureAwait(false);
        if (!reply.TryGetProperty("evt", out var evt) || evt.GetString() != "READY")
            throw new InvalidDataException("Discord did not accept the handshake.");
        connected = true;
    }

    private static byte[] Command(string nonce, object? activity) => JsonSerializer.SerializeToUtf8Bytes(
        new { cmd = "SET_ACTIVITY", nonce, args = new { pid = Environment.ProcessId, activity } });

    public async Task SetAsync(PlaybackActivity item, long start, CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct, Closed);
        budget.CancelAfter(2000);
        string title = item.Title.PadRight(2);
        string? state = item.Ready && !item.Playing
            ? item.Episode == null ? "Paused" : item.Episode + " • Paused" : item.Episode;
        long? end = item.Duration > 0 ? start + item.Duration : null;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var nonce = Guid.NewGuid().ToString("N");
            var activity = JsonSerializer.SerializeToElement(new
            {
                type = 3, details = title, name = item.Ready && attempt == 0 ? title : null, state,
                timestamps = item.Playing ? new { start, end } : null
            }, Json);
            await SendAsync(1, Command(nonce, activity), budget.Token).ConfigureAwait(false);
            var reply = await replies.Reader.ReadAsync(budget.Token).ConfigureAwait(false);
            if (!reply.TryGetProperty("nonce", out var echoed) || echoed.GetString() != nonce)
                throw new InvalidDataException("Unexpected Discord response.");
            if (!reply.TryGetProperty("evt", out var evt) || evt.GetString() != "ERROR") return;
            if (!item.Ready) return;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (connected && !closed.IsCancellationRequested)
        {
            using var budget = new CancellationTokenSource(500);
            try { await SendAsync(1, Command(Guid.NewGuid().ToString("N"), null), budget.Token).ConfigureAwait(false); }
            catch (Exception error) when (error is IOException or OperationCanceledException or InvalidOperationException) { }
        }
        closed.Cancel();
        await reader.ConfigureAwait(false);
        writing.Dispose();
        closed.Dispose();
    }
}

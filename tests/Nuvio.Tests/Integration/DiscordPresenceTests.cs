using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text.Json;
using Nuvio.Windows.Integration;

namespace Nuvio.Tests.Integration;

public sealed class DiscordPresenceTests
{
    private const string TestId = "123456789012345678";

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(1000);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string name = "nuvio-test-" + Guid.NewGuid().ToString("N");
        private readonly CancellationTokenSource timeout = new(TimeSpan.FromSeconds(8));
        private readonly NamedPipeServerStream server;
        internal Fixture() => server = new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        internal async Task<Stream> ConnectAsync(CancellationToken ct)
        {
            var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await client.ConnectAsync(ct);
            return client;
        }

        internal async Task StartAsync()
        {
            await server.WaitForConnectionAsync(timeout.Token);
            var handshake = await ReceiveAsync(0);
            Assert.Equal(1, handshake.GetProperty("v").GetInt32());
            Assert.Equal(TestId, handshake.GetProperty("client_id").GetString());
            await SendAsync(1, new { evt = "READY" });
        }

        internal async Task<JsonElement> ReceiveAsync(int opcode)
        {
            byte[] header = new byte[8];
            await server.ReadExactlyAsync(header, timeout.Token);
            Assert.Equal(opcode, BinaryPrimitives.ReadInt32LittleEndian(header));
            int length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
            Assert.InRange(length, 1, 4096);
            byte[] payload = new byte[length];
            await server.ReadExactlyAsync(payload, timeout.Token);
            return JsonSerializer.Deserialize<JsonElement>(payload);
        }

        internal async Task SendAsync(int opcode, object payload)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(payload);
            await server.WriteAsync(BitConverter.GetBytes(opcode), timeout.Token);
            await server.WriteAsync(BitConverter.GetBytes(bytes.Length), timeout.Token);
            await server.WriteAsync(bytes, timeout.Token);
        }

        internal Task RespondAsync(JsonElement frame, bool reject = false) =>
            SendAsync(1, new { nonce = frame.GetProperty("nonce"), evt = reject ? "ERROR" : null });

        public void Dispose()
        {
            server.Dispose();
            timeout.Dispose();
        }
    }

    private static JsonElement Activity(JsonElement message)
    {
        Assert.Equal("SET_ACTIVITY", message.GetProperty("cmd").GetString());
        var args = message.GetProperty("args");
        Assert.Equal(Environment.ProcessId, args.GetProperty("pid").GetInt32());
        return args.GetProperty("activity");
    }

    [Fact]
    public async Task NamedPipePublishesWatchStateHandlesPingRejectionPauseAndClear()
    {
        using var server = new Fixture();
        await using var presence = new DiscordPresence(TestId, new Clock(), server.ConnectAsync);
        var watching = new PlaybackActivity(true, true, "Test series", "S1, E2", 15, 60);
        presence.Update(watching);
        await server.StartAsync();
        var command = await server.ReceiveAsync(1);
        var value = Activity(command);
        Assert.Equal(3, value.GetProperty("type").GetInt32());
        Assert.Equal("Test series", value.GetProperty("name").GetString());
        Assert.Equal("S1, E2", value.GetProperty("state").GetString());
        Assert.Equal(985, value.GetProperty("timestamps").GetProperty("start").GetInt64());
        Assert.Equal(1045, value.GetProperty("timestamps").GetProperty("end").GetInt64());
        Assert.False(value.TryGetProperty("assets", out _));
        await server.RespondAsync(command, reject: true);

        var fallback = await server.ReceiveAsync(1);
        Assert.False(Activity(fallback).TryGetProperty("name", out _));
        Assert.Equal("Test series", Activity(fallback).GetProperty("details").GetString());
        await server.RespondAsync(fallback);
        await server.SendAsync(3, new { ping = true });
        Assert.True((await server.ReceiveAsync(4)).GetProperty("ping").GetBoolean());

        presence.Update(watching with { Position = 16 });
        presence.Update(watching with { Playing = false, Position = 17 });
        var pause = await server.ReceiveAsync(1);
        Assert.Equal("S1, E2 • Paused", Activity(pause).GetProperty("state").GetString());
        Assert.False(Activity(pause).TryGetProperty("timestamps", out _));
        await server.RespondAsync(pause);

        var clearing = server.ReceiveAsync(1);
        await presence.DisposeAsync();
        Assert.Equal(JsonValueKind.Null, Activity(await clearing).ValueKind);
    }

    [Fact]
    public async Task PendingStatesCoalesceAndPipeLossCannotStallSignOut()
    {
        using var server = new Fixture();
        await using var presence = new DiscordPresence(TestId, new Clock(), server.ConnectAsync);
        presence.Update(PlaybackActivity.Idle);
        await server.StartAsync();
        var command = await server.ReceiveAsync(1);
        for (int i = 0; i < 200; i++) presence.Update(PlaybackActivity.Browsing($"Item {i}"));
        await server.RespondAsync(command);
        var latest = Activity(await server.ReceiveAsync(1));
        Assert.Equal("Viewing Item 199", latest.GetProperty("details").GetString());
        server.Dispose();
        await presence.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
    }
}

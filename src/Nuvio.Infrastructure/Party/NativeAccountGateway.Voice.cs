using System.Net.WebSockets;
using System.Text.Json;
using Nuvio.Application.Party;

namespace Nuvio.Infrastructure.Accounts;

public sealed partial class NativeAccountGateway
{
    private sealed partial class Connection : IPartyVoiceRemote
    {
        public async Task<IVoiceChannel> ConnectVoiceAsync(Guid room, Guid seat, CancellationToken ct)
        {
            if (!VoiceEnabled || !PartiesEnabled) throw new PartyException("This server has no voice support.");
            // Revalidate the active seat and renew the session through the shared, serialized native client.
            var path = $"party/{room:D}/voice";
            await AuthorizedAsync<VoiceMember[]>($"{path}/participants?member_id={seat:D}", null, ct).ConfigureAwait(false);
            string token;
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try { token = tokens?.AccessToken ?? throw SignedOut(); }
            finally { gate.Release(); }

            var uri = new UriBuilder($"{Server}/v1/{path}/ws?member_id={seat:D}");
            uri.Scheme = uri.Scheme == "https" ? "wss" : "ws";
            var channel = new VoiceChannel();
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(TimeSpan.FromSeconds(8));
                await channel.ConnectAsync(uri.Uri, token, deadline.Token).ConfigureAwait(false);
                return channel;
            }
            catch (Exception error) when (error is WebSocketException or HttpRequestException or
                OperationCanceledException or InvalidOperationException)
            {
                channel.Dispose();
                ct.ThrowIfCancellationRequested();
                throw new PartyException("Voice could not connect to this room.");
            }
        }
    }

    private sealed class VoiceChannel : IVoiceChannel
    {
        private readonly ClientWebSocket socket = new();
        private readonly HttpMessageInvoker transport = new(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            Credentials = null
        });
        private readonly byte[] buffer = new byte[16 * 1024 + 16];
        private sealed record Frame(string Type, VoiceMember[]? Participants = null);

        public Task ConnectAsync(Uri uri, string bearer, CancellationToken ct)
        {
            socket.Options.SetRequestHeader("Authorization", "Bearer " + bearer);
            return socket.ConnectAsync(uri, transport, ct);
        }

        public Task StateAsync(bool muted, bool deafened, CancellationToken ct)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { type = "state", muted, deafened, speaking = false });
            return SendAsync(bytes, WebSocketMessageType.Text, ct);
        }

        public Task SendAsync(byte[] pcm, CancellationToken ct) => SendAsync(pcm, WebSocketMessageType.Binary, ct);

        private async Task SendAsync(byte[] bytes, WebSocketMessageType type, CancellationToken ct)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            await socket.SendAsync(bytes.AsMemory(), type, true, timeout.Token).ConfigureAwait(false);
        }

        public async Task<VoicePacket> ReceiveAsync(CancellationToken ct)
        {
            while (true)
            {
                int used = 0;
                ValueWebSocketReceiveResult result;
                do
                {
                    if (used >= buffer.Length) throw InvalidResponse();
                    result = await socket.ReceiveAsync(buffer.AsMemory(used), ct).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close) throw new WebSocketException();
                    used += result.Count;
                } while (!result.EndOfMessage);

                if (result.MessageType == WebSocketMessageType.Binary)
                {
                    if (used != IPartyAudio.FrameBytes + 16) continue;
                    return new VoicePacket(new Guid(buffer.AsSpan(0, 16), bigEndian: true), buffer[16..used]);
                }
                var frame = JsonSerializer.Deserialize<Frame>(buffer.AsSpan(0, used), Json);
                if (frame is { Type: "participants", Participants: { Length: <= 100 } people } &&
                    people.All(p => p is { DisplayName.Length: <= 128 }))
                    return new VoicePacket(Guid.Empty, Members: people);
            }
        }

        public void Dispose()
        {
            socket.Dispose();
            transport.Dispose();
        }
    }
}

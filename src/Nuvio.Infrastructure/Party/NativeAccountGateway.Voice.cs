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
            return await OpenPartySocketAsync(new VoiceChannel(), path, seat, ct).ConfigureAwait(false);
        }
    }

    private sealed class VoiceChannel : PartySocket, IVoiceChannel
    {
        private readonly byte[] buffer = new byte[16 * 1024 + 16];
        private sealed record Frame(string Type, VoiceMember[]? Participants = null);

        public Task StateAsync(bool muted, bool deafened, bool speaking, CancellationToken ct)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { type = "state", muted, deafened, speaking });
            return SendAsync(bytes, WebSocketMessageType.Text, ct);
        }

        public Task SendAsync(byte[] pcm, CancellationToken ct) => SendAsync(pcm, WebSocketMessageType.Binary, ct);

        public async Task<VoicePacket> ReceiveAsync(CancellationToken ct)
        {
            while (true)
            {
                var (type, used) = await ReadFrameAsync(buffer, ct).ConfigureAwait(false);
                if (type == WebSocketMessageType.Binary)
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
    }
}

using System.Net.WebSockets;
using System.Text.Json;
using Nuvio.Application.Party;
using Nuvio.Domain.Party;

namespace Nuvio.Infrastructure.Accounts;

public sealed partial class NativeAccountGateway
{
    private sealed partial class Connection : IPartyRealtimeRemote
    {
        public async Task<IPartyChannel> ConnectPartyAsync(Guid room, Guid seat, CancellationToken ct)
        {
            if (!PartiesEnabled) throw new PartyException("This server has no party support.");
            return await OpenPartySocketAsync(new PartyChannel(), $"party/{room:D}", seat, ct).ConfigureAwait(false);
        }
    }

    private sealed class PartyChannel : PartySocket, IPartyChannel
    {
        private readonly byte[] buffer = new byte[64 * 1024];
        private sealed record Frame(string Type, string? Event = null, JsonElement Payload = default, JsonElement Data = default);

        public async Task TrackAsync(PartyReadiness status, CancellationToken ct)
        {
            // Only the readiness label goes over the wire. The API supplies the authenticated seat.
            var body = JsonSerializer.SerializeToUtf8Bytes(new
            {
                type = "track", payload = new { status = status.ToString().ToLowerInvariant() }
            });
            try { await SendAsync(body, WebSocketMessageType.Text, ct).ConfigureAwait(false); }
            catch (Exception error) when (error is WebSocketException or InvalidOperationException)
            {
                throw new PartyException("Could not update room presence.");
            }
        }

        public async Task<PartyUpdate> ReceiveAsync(CancellationToken ct)
        {
            try
            {
                while (true)
                {
                    var (type, used) = await ReadFrameAsync(buffer, ct).ConfigureAwait(false);
                    if (type != WebSocketMessageType.Text) continue;
                    var frame = JsonSerializer.Deserialize<Frame>(buffer.AsSpan(0, used), Json);
                    if (frame is { Type: "presence", Data.ValueKind: JsonValueKind.Object })
                        return ParsePresence(frame.Data);
                    if (frame is not { Type: "broadcast", Payload.ValueKind: JsonValueKind.Object }) continue;
                    var data = frame.Payload;
                    switch (frame.Event)
                    {
                        case "state" when data.Deserialize<PartyPlayback>(Json) is { } state:
                            return new PartyUpdate.State(state);
                        case "chat" when data.Deserialize<PartyMessage>(Json) is { } row && Connection.Valid(row):
                            return new PartyUpdate.Chat(row);
                        case "ended":
                            return new PartyUpdate.Ended();
                        case "member_left" when data.TryGetProperty("member_id", out var id) && id.TryGetGuid(out var member):
                            return new PartyUpdate.Departed(member);
                        case "member_joined" or "control" or "media":
                            return new PartyUpdate.Refresh();
                    }
                }
            }
            catch (Exception error) when (error is WebSocketException or InvalidOperationException or JsonException
                || error is OperationCanceledException && !ct.IsCancellationRequested)
            {
                throw new PartyException("Live room updates were interrupted.");
            }
        }

        private static PartyUpdate ParsePresence(JsonElement data)
        {
            var changes = new Dictionary<Guid, PartyReadiness>();
            if (data.TryGetProperty("joins", out var joins))
                foreach (var item in joins.EnumerateObject())
                    if (Guid.TryParse(item.Name, out var member) && item.Value.ValueKind == JsonValueKind.Object &&
                        item.Value.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String)
                        changes[member] = status.GetString() switch
                        {
                            "ready" => PartyReadiness.Ready,
                            "buffering" => PartyReadiness.Buffering,
                            "companion" => PartyReadiness.Companion,
                            _ => PartyReadiness.Unknown
                        };
            if (data.TryGetProperty("leaves", out var leaves))
                foreach (var item in leaves.EnumerateObject())
                    if (Guid.TryParse(item.Name, out var member)) changes[member] = PartyReadiness.Unknown;
            return new PartyUpdate.Presence(changes);
        }
    }
}

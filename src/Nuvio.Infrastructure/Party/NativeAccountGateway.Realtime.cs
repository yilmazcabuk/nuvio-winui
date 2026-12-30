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
        private readonly SemaphoreSlim writing = new(1, 1);
        private sealed record Frame(string Type, string? Event = null, JsonElement Payload = default, JsonElement Data = default);

        public Task TrackAsync(PartyPresence presence, CancellationToken ct) =>
            WriteAsync(JsonSerializer.SerializeToUtf8Bytes(new
            {
                type = "track",
                payload = new { status = presence.Status.ToString().ToLowerInvariant(), media_key = presence.MediaKey }
            }), ct);

        public Task ReactAsync(PartyReaction reaction, CancellationToken ct) =>
            WriteAsync(JsonSerializer.SerializeToUtf8Bytes(new
            {
                type = "broadcast", @event = "reaction",
                payload = new { reaction = reaction.ToString().ToLowerInvariant() }
            }), ct);

        // ClientWebSocket allows a single writer. Presence and reaction sends may overlap.
        private async Task WriteAsync(byte[] body, CancellationToken ct)
        {
            await writing.WaitAsync(ct).ConfigureAwait(false);
            try { await SendAsync(body, WebSocketMessageType.Text, ct).ConfigureAwait(false); }
            catch (Exception error) when (error is WebSocketException or InvalidOperationException ||
                error is OperationCanceledException && !ct.IsCancellationRequested)
            {
                throw new PartyException("Could not send a live room update.");
            }
            finally { writing.Release(); }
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
                        case "reaction" when data.TryGetProperty("member_id", out var sender) &&
                            sender.ValueKind == JsonValueKind.String && sender.TryGetGuid(out var seat) &&
                            data.TryGetProperty("reaction", out var value) && value.ValueKind == JsonValueKind.String:
                            if (ParseReaction(value.GetString()) is { } reaction)
                                return new PartyUpdate.Reaction(seat, reaction);
                            break;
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

        private static PartyReaction? ParseReaction(string? token) => token switch
        {
            "heart" => PartyReaction.Heart,
            "laugh" => PartyReaction.Laugh,
            "wow" => PartyReaction.Wow,
            "clap" => PartyReaction.Clap,
            "sad" => PartyReaction.Sad,
            "fire" => PartyReaction.Fire,
            _ => null
        };

        private static PartyUpdate ParsePresence(JsonElement data)
        {
            var changes = new Dictionary<Guid, PartyPresence>();
            if (data.TryGetProperty("joins", out var joins) && joins.ValueKind == JsonValueKind.Object)
                foreach (var item in joins.EnumerateObject())
                {
                    if (!Guid.TryParse(item.Name, out var member) || item.Value.ValueKind != JsonValueKind.Object) continue;
                    string? key = item.Value.TryGetProperty("media_key", out var media) && media.ValueKind == JsonValueKind.String
                        ? media.GetString() : null;
                    string? status = item.Value.TryGetProperty("status", out var state) && state.ValueKind == JsonValueKind.String
                        ? state.GetString() : null;
                    changes[member] = new(status switch
                    {
                        "ready" => PartyReadiness.Ready,
                        "buffering" => PartyReadiness.Buffering,
                        "companion" => PartyReadiness.Companion,
                        "loading" => PartyReadiness.Loading,
                        "paused" => PartyReadiness.Paused,
                        "away" => PartyReadiness.Away,
                        _ => PartyReadiness.Unknown
                    }, key);
                }
            if (data.TryGetProperty("leaves", out var leaves) && leaves.ValueKind == JsonValueKind.Object)
                foreach (var item in leaves.EnumerateObject())
                    if (Guid.TryParse(item.Name, out var member)) changes[member] = new(PartyReadiness.Disconnected, null);
            return new PartyUpdate.Presence(changes);
        }
    }
}

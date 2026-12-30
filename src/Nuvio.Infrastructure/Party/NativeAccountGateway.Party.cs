using Nuvio.Application.Party;
using Nuvio.Domain.Party;

namespace Nuvio.Infrastructure.Accounts;

public sealed partial class NativeAccountGateway
{
    private sealed partial class Connection : IPartyRemote
    {
        public bool PartiesEnabled => endpoint.PartiesEnabled;
        public bool VoiceEnabled => endpoint.VoiceEnabled;

        public Task<long> ClockAsync(CancellationToken ct) =>
            endpoint.SendAsync<long>("party/clock", null, ct);

        public Task<PartyPreview> PreviewAsync(string code, CancellationToken ct) =>
            endpoint.SendAsync<PartyPreview>("party/preview/" + (PartySnapshot.ParseCode(code) ?? throw InvalidResponse()),
                null, ct);

        public Task<PartySnapshot> UpdateRoomAsync(RoomRequest request, CancellationToken ct)
        {
            var deviceId = request.Identity.DeviceId;
            var room = $"party/{request.Room:D}";
            var seat = new { deviceId };
            return request.Action switch
            {
                RoomAction.Create => Post("party", new { request.Identity, request.Media, request.Playback }),
                RoomAction.Join => Post("party/join", new { request.Identity, request.Code }),
                RoomAction.Heartbeat => Post(room + "/heartbeat", seat),
                RoomAction.ChangePlayback => Put(room, new { deviceId, request.Playback }),
                RoomAction.AdvanceEpisode => Put(room, new { deviceId, request.Media, request.Playback }),
                RoomAction.HostOnly => Put(room + "/host-only", new { deviceId, request.HostOnly }),
                RoomAction.TransferHost => Post(room + "/host", new { deviceId, memberId = request.TransferTo }),
                RoomAction.Remove => Post(room + "/members/remove", new { deviceId, memberId = request.RemoveMember }),
                RoomAction.Leave => Post(room + "/leave", seat),
                RoomAction.End => Post(room + "/end", seat),
                _ => throw InvalidResponse()
            };

            Task<PartySnapshot> Post(string path, object body) => AuthorizedAsync<PartySnapshot>(path, body, ct);
            Task<PartySnapshot> Put(string path, object body) => AuthorizedAsync<PartySnapshot>(path, body, ct, HttpMethod.Put);
        }

        private sealed record MessagePage(PartyMessage[] Messages, string? Error = null);
        private sealed record SentMessage(PartyMessage? Message, string? Error = null);
        internal static bool IsChatResponse<T>() => typeof(T) == typeof(MessagePage) || typeof(T) == typeof(SentMessage);

        private async Task<T> ChatAsync<T>(string path, object? body, CancellationToken ct)
        {
            // A stalled chat endpoint must not hold the account's token-rotation lock. Renewal
            // still goes through AuthorizedAsync, including a single retry on an expired token.
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(3));
            try
            {
                Tokens current;
                await gate.WaitAsync(deadline.Token).ConfigureAwait(false);
                try { current = tokens ?? throw SignedOut(); }
                finally { gate.Release(); }
                if (!endpoint.DueForRenewal(current))
                {
                    try { return await endpoint.SendAsync<T>(path, body, deadline.Token, current.AccessToken).ConfigureAwait(false); }
                    catch (TokenExpiredException) { }
                }
                return await AuthorizedAsync<T>(path, body, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new PartyException("Chat timed out. Please try again.");
            }
        }

        public async Task<PartyMessage[]> MessagesAsync(Guid room, string device, long after, CancellationToken ct)
        {
            string path = $"party/{room:D}/messages?device_id={Uri.EscapeDataString(device)}";
            if (after > 0) path += FormattableString.Invariant($"&after={after}");
            var page = await ChatAsync<MessagePage>(path, null, ct).ConfigureAwait(false);
            CheckChat(page.Error);
            if (page.Messages.Length > 100 || page.Messages.Any(m => !Valid(m))) throw InvalidResponse();
            return page.Messages;
        }

        public async Task<PartyMessage> SendMessageAsync(Guid room, string device, string text, Guid clientId, CancellationToken ct)
        {
            var sent = await ChatAsync<SentMessage>($"party/{room:D}/messages",
                new { deviceId = device, body = text, clientId }, ct).ConfigureAwait(false);
            CheckChat(sent.Error);
            return Valid(sent.Message) ? sent.Message! : throw InvalidResponse();
        }

        internal static bool Valid(PartyMessage? m) => m is { Id: > 0, Body.Length: > 0 and <= 1000, Name.Length: <= 128 };

        private static void CheckChat(string? error)
        {
            if (error is "not_member" or "removed" or "party_ended") throw new PartyException("The chat ended.", true);
            if (error != null) throw new PartyException("Chat is unavailable. Please try again.");
        }
    }
}

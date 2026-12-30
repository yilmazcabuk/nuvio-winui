using System.Net.WebSockets;
using Nuvio.Application.Accounts;
using Nuvio.Application.Party;

namespace Nuvio.Infrastructure.Accounts;

public sealed partial class NativeAccountGateway
{
    private sealed partial class Connection
    {
        private async Task<T> OpenPartySocketAsync<T>(T channel, string path, Guid seat, CancellationToken ct)
            where T : PartySocket
        {
            var uri = new UriBuilder($"{Server}/v1/{path}/ws?member_id={seat:D}");
            uri.Scheme = uri.Scheme == "https" ? "wss" : "ws";
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(TimeSpan.FromSeconds(8));
                string token;
                await gate.WaitAsync(deadline.Token).ConfigureAwait(false);
                try { token = tokens?.AccessToken ?? throw SignedOut(); }
                finally { gate.Release(); }
                await channel.ConnectAsync(uri.Uri, token, deadline.Token).ConfigureAwait(false);
                return channel;
            }
            catch (Exception error) when (error is WebSocketException or HttpRequestException or
                OperationCanceledException or InvalidOperationException or AccountException)
            {
                channel.Dispose();
                ct.ThrowIfCancellationRequested();
                throw new PartyException("Could not connect to this room.");
            }
        }
    }

    private abstract class PartySocket : IDisposable
    {
        private readonly ClientWebSocket socket = new();
        private readonly HttpMessageInvoker transport = new(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            Credentials = null
        });

        public Task ConnectAsync(Uri uri, string bearer, CancellationToken ct)
        {
            socket.Options.SetRequestHeader("Authorization", "Bearer " + bearer);
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(10);
            socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(5);
            return socket.ConnectAsync(uri, transport, ct);
        }

        protected async Task SendAsync(byte[] bytes, WebSocketMessageType type, CancellationToken ct)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            await socket.SendAsync(bytes.AsMemory(), type, true, timeout.Token).ConfigureAwait(false);
        }

        protected async Task<(WebSocketMessageType Type, int Count)> ReadFrameAsync(byte[] buffer, CancellationToken ct)
        {
            int used = 0;
            ValueWebSocketReceiveResult result;
            do
            {
                if (used == buffer.Length) throw InvalidResponse();
                result = await socket.ReceiveAsync(buffer.AsMemory(used), ct).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close) throw new WebSocketException();
                used += result.Count;
            } while (!result.EndOfMessage);
            return (result.MessageType, used);
        }

        public void Dispose()
        {
            socket.Dispose();
            transport.Dispose();
        }
    }
}

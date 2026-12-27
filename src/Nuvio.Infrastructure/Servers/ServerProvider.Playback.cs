using System.Text.Json;
using Nuvio.Application.Servers;
using Nuvio.Domain.Servers;

namespace Nuvio.Infrastructure.Servers;

public sealed partial class ServerProvider
{
    private sealed record Plan(ServerItem Item, string Path, string Session, string SourceId)
    {
        public override string ToString() => Item.ToString();
    }

    public async Task<IServerStream> OpenAsync(ServerConnection server, ServerItem item, CancellationToken ct)
    {
        if (!item.Playable) throw new ServerException(ServerFailure.Unsupported);
        var plan = server.Identity.Kind switch
        {
            ServerKind.Plex => await PlexPlanAsync(server, item, ct).ConfigureAwait(false),
            ServerKind.Silo => await SiloPlanAsync(server, item, ct).ConfigureAwait(false),
            _ => await MediaPlanAsync(server, item, ct).ConfigureAwait(false)
        };
        ct.ThrowIfCancellationRequested();
        using var check = Request(server, HttpMethod.Get, plan.Path);
        return new StreamSession(this, server, plan);
    }

    private async Task<Plan> MediaPlanAsync(ServerConnection server, ServerItem item, CancellationToken ct)
    {
        var id = Segment(item.Id);
        var json = await CallAsync(server, $"/Items/{id}/PlaybackInfo", ct,
            new { UserId = server.UserId, MaxStreamingBitrate = 1_000_000_000, EnableDirectPlay = true,
                EnableTranscoding = false, EnableDirectStream = false, AutoOpenLiveStream = false }).ConfigureAwait(false);
        var source = Rows(json, "MediaSources").FirstOrDefault(row =>
            Text(row, "Id") != null && Value(row, "SupportsDirectPlay").ValueKind != JsonValueKind.False);
        if (Text(source, "Id") is not { } mediaId) throw new ServerException(ServerFailure.Unsupported);
        var session = Required(json, "PlaySessionId");
        return new(item, $"/Videos/{id}/stream?static=true&mediaSourceId={Segment(mediaId)}" +
            $"&playSessionId={Segment(session)}&deviceId={Segment(server.DeviceId)}", session, mediaId);
    }

    private async Task<Plan> PlexPlanAsync(ServerConnection server, ServerItem item, CancellationToken ct)
    {
        var json = await CallAsync(server, $"/library/metadata/{Segment(item.Id)}", ct).ConfigureAwait(false);
        var found = Rows(Value(json, "MediaContainer"), "Metadata").FirstOrDefault(row => Text(row, "ratingKey") == item.Id);
        var parts = Rows(found, "Media").SelectMany(media => Rows(media, "Part").Take(2).ToArray() is [var one]
            ? new[] { one } : []).Where(part => Value(part, "accessible").ValueKind != JsonValueKind.False);
        var key = parts.Select(part => Text(part, "key")).OfType<string>()
            .FirstOrDefault(key => key.StartsWith("/library/parts/", StringComparison.Ordinal) &&
                !key.Contains("..") && key.IndexOfAny(['%', '?']) < 0) ?? throw new ServerException(ServerFailure.Unsupported);
        return new(item, key, Guid.NewGuid().ToString("N"), item.Id);
    }

    private Task ReportAsync(ServerConnection server, Plan plan, ServerReport report, CancellationToken ct)
    {
        bool stop = report.Event == ServerEvent.Stop;
        // A cancelled open must only release an already-started Silo plan.
        if (stop && report.Sequence == 1 && server.Identity.Kind != ServerKind.Silo) return Task.CompletedTask;
        if (server.Identity.Kind == ServerKind.Plex)
        {
            string state = stop ? "stopped" : report.Paused ? "paused" : "playing";
            string key = Segment(plan.Item.Id);
            return CallAsync(server, $"/:/timeline?ratingKey={key}&key=%2Flibrary%2Fmetadata%2F{key}&state={state}" +
                $"&time={report.PositionMs}&duration={report.DurationMs}&hasMDE=1&session={plan.Session}", ct, ignoreResult: true);
        }
        if (server.Identity.Kind == ServerKind.Silo)
        {
            if (report.Event == ServerEvent.Start) return Task.CompletedTask;
            string path = $"/api/v2/playback/{Segment(plan.Session)}";
            object body = stop
                ? new { installation_id = plan.SourceId, stop_id = plan.Session, sequence = report.Sequence,
                    position = report.PositionMs / 1000d, is_paused = true }
                : new { installation_id = plan.SourceId, sequence = report.Sequence,
                    position = report.PositionMs / 1000d, is_paused = report.Paused };
            return CallAsync(server, stop ? path : path + "/progress", ct, body,
                stop ? HttpMethod.Delete : HttpMethod.Post, ignoreResult: true);
        }
        var suffix = report.Event == ServerEvent.Start ? "" : stop ? "/Stopped" : "/Progress";
        var name = report.Event switch
        {
            ServerEvent.Pause => "Pause", ServerEvent.Resume => "Unpause", ServerEvent.Progress => "TimeUpdate", _ => null
        };
        return CallAsync(server, "/Sessions/Playing" + suffix, ct,
            new { ItemId = plan.Item.Id, MediaSourceId = plan.SourceId, PlaySessionId = plan.Session,
                PositionTicks = report.PositionMs * TimeSpan.TicksPerMillisecond, IsPaused = report.Paused,
                PlayMethod = "DirectPlay", EventName = name }, ignoreResult: true);
    }

    private sealed class StreamSession : IServerStream
    {
        private readonly ServerProvider provider;
        private readonly Plan plan;
        private readonly PlaybackRelay relay;
        private volatile ServerConnection current;

        public StreamSession(ServerProvider provider, ServerConnection server, Plan plan)
        {
            this.provider = provider;
            this.plan = plan;
            current = server;
            relay = new PlaybackRelay(provider.client, method => Request(current, method, plan.Path));
        }

        public string Source => relay.Source;
        public Task ReportAsync(ServerConnection server, ServerReport report, CancellationToken ct)
        {
            current = server;
            return provider.ReportAsync(server, plan, report, ct);
        }
        public ValueTask DisposeAsync() => relay.DisposeAsync();
    }
}

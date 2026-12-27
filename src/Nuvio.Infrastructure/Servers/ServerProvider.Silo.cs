using System.Text.Json;
using Nuvio.Application.Servers;
using Nuvio.Domain.Servers;

namespace Nuvio.Infrastructure.Servers;

public sealed partial class ServerProvider
{
    private async Task<ServerConnection> SiloLoginAsync(ServerConnection server, ServerLogin login,
        DateTimeOffset now, CancellationToken ct)
    {
        var info = await CallAsync(server, "/api/v2/system/info", ct).ConfigureAwait(false);
        if (Number(info, "api_major") != 2) throw Invalid();
        var pair = await CallAsync(server, "/api/v2/auth/login", ct,
            new { username = login.Username, password = login.Secret }).ConfigureAwait(false);
        var user = Value(pair, "user");
        if (Value(user, "password_change_required").ValueKind == JsonValueKind.True)
            throw new ServerException(ServerFailure.Rejected);
        var signed = Pair(server, pair, now) with { ServerId = Required(user, "id") };
        var profiles = Rows(await CallAsync(signed, "/api/v2/profiles", ct).ConfigureAwait(false), "items").ToArray();
        var matches = profiles.Where(p => login.Profile.Length == 0 ||
            string.Equals(Text(p, "name"), login.Profile, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length != 1) throw new ServerException(ServerFailure.Profile);
        var profile = matches[0];
        var id = Required(profile, "id");
        string? token = null;
        if (Value(profile, "has_pin").ValueKind == JsonValueKind.True)
        {
            if (login.Pin.Length == 0) throw new ServerException(ServerFailure.Profile);
            var verified = await CallAsync(signed, $"/api/v2/profiles/{Segment(id)}/verify-pin", ct,
                new { pin = login.Pin }).ConfigureAwait(false);
            if (Value(verified, "valid").ValueKind != JsonValueKind.True)
                throw new ServerException(ServerFailure.Profile);
            token = Token(Text(verified, "profile_token"));
        }
        return signed with
        {
            UserId = id, ProfileToken = token,
            Identity = signed.Identity with { Account = login.Username + " · " + (Label(profile, "name") ?? id) }
        };
    }

    private static ServerConnection Pair(ServerConnection server, JsonElement pair, DateTimeOffset now)
    {
        int seconds = Number(pair, "expires_in") ?? 0;
        return server with
        {
            Access = Token(Text(pair, "access_token")), Refresh = Token(Text(pair, "refresh_token") ?? server.Refresh),
            Expires = seconds > 0 ? now.AddSeconds(seconds) : null,
            RenewAt = seconds > 0 ? now.AddSeconds(Math.Max(0, seconds - Math.Max(60, seconds / 2d))) : null
        };
    }

    public async Task<ServerConnection> RefreshAsync(ServerConnection server, DateTimeOffset now, CancellationToken ct)
    {
        if (server.Identity.Kind != ServerKind.Silo || server.Refresh == null) throw new ServerException(ServerFailure.Expired);
        var fresh = await CallAsync(server with { UserId = "", ProfileToken = null, Access = "" },
            "/api/v2/auth/refresh", ct, new { refresh_token = server.Refresh }).ConfigureAwait(false);
        if (Text(Value(fresh, "user"), "id") is { } userId && userId != server.ServerId)
            throw new ServerException(ServerFailure.Expired);
        return Pair(server, fresh, now);
    }

    private static object SiloStart(ServerConnection server, string installation, string file)
    {
        string[] video = ["h264", "hevc", "av1", "vp9"];
        string[] audio = ["aac", "ac3", "eac3", "dts", "flac", "mp3", "opus"];
        string[] containers = ["mp4", "mkv", "webm", "mov", "mpegts"];
        var hdr = new { hdr10 = false, hdr10_plus = false, hlg = false, dolby_vision_profiles = Array.Empty<int>() };
        return new
        {
            installation_id = installation, protocol_version = 3,
            client_features = new[] { "playback_plan_v3", "direct_stream_resume_v1" }, file_id = file,
            profile_id = server.UserId, playback_attempt_id = Guid.NewGuid().ToString("N"), quality_preference = "auto",
            subtitle_fidelity_preference = "preserve", start_position = 0,
            client_capabilities = new
            {
                video_evidence = "exact", audio_evidence = "exact", codecs_video = video, codecs_audio = audio,
                codecs_video_hardware = Array.Empty<string>(), containers, max_resolution = "2160p", hdr = false, hdr_details = hdr,
                video_decode = video.Select(codec => new { codec, hardware = false, bit_depths = new[] { 8, 10 } })
            },
            client_playback_context = new
            {
                protocol_version = 3, form_factor = "mobile", app_version = "1.0", device = new { platform = "android" },
                output = new { hdr_details = hdr, output_context_id = "1" },
                deliveries = new
                {
                    original_http = new
                    {
                        enabled = true, supported_on_device = true, containers, video_codecs = video,
                        audio_decode_codecs = audio, audio_passthrough_codecs = Array.Empty<string>(),
                        subtitles = new { embedded_text = true, sidecar_text = false, ass_styling = true,
                            embedded_bitmap = true, sidecar_bitmap = false, font_attachments = false },
                        features = Array.Empty<string>(), transformations = Array.Empty<string>(), auth_header_refresh = false,
                        validated_claims = new[] { "client_managed_dynamic_range_v1", "client_selected_audio_track_v1" }
                    }
                }
            }
        };
    }

    private async Task<Plan> SiloPlanAsync(ServerConnection server, ServerItem item, CancellationToken ct)
    {
        var capability = await CallAsync(server, "/api/v2/playback/capabilities", ct).ConfigureAwait(false);
        if (Text(capability, "state") != "available" || Value(capability, "allowed").ValueKind != JsonValueKind.True ||
            !Rows(capability, "protocol_versions").Any(n => n.ToString() == "3") ||
            !Rows(capability, "features").Any(f => f.ToString() == "sequenced_progress_v1"))
            throw new ServerException(ServerFailure.Unsupported);
        string installation = Required(capability, "installation_id");
        var watch = await CallAsync(server, $"/api/v2/watch/{Segment(item.Id)}", ct).ConfigureAwait(false);
        if (Text(watch, "content_id") is { } id && id != item.Id) throw Invalid();
        var preferred = Text(Value(watch, "user_data"), "last_file_id");
        var file = Rows(watch, "versions").Select(v => Text(v, "file_id")).OfType<string>()
            .OrderByDescending(f => f == preferred).FirstOrDefault() ?? throw new ServerException(ServerFailure.Unsupported);
        var decision = await CallAsync(server, "/api/v2/playback/start", ct, SiloStart(server, installation, file)).ConfigureAwait(false);
        if (Text(decision, "outcome") != "playable") throw new ServerException(ServerFailure.Unsupported);
        string session = Required(decision, "session_id");
        var plan = Value(decision, "playback_plan");
        string? path = Text(Value(plan, "stream"), "url");
        string origin = server.Identity.Address;
        if (path?.StartsWith(origin + "/", StringComparison.Ordinal) == true) path = path[origin.Length..];
        if (Text(plan, "delivery") == "original_http" && path?.StartsWith('/') == true &&
            !path.StartsWith("//", StringComparison.Ordinal) && !path.Contains('\\'))
            return new(item, path, session, installation);
        await ReportAsync(server, new(item, "", session, installation),
            new(ServerEvent.Stop, 0, 0, true, 1), ct).ConfigureAwait(false);
        throw new ServerException(ServerFailure.Unsupported);
    }
}

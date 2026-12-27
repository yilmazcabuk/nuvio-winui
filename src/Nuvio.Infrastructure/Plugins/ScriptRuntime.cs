using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Jint;
using Nuvio.Application.Plugins;
using Nuvio.Application.Streams;
using Nuvio.Domain.Streams;
using Nuvio.Infrastructure.Streams;

namespace Nuvio.Infrastructure.Plugins;

/// <summary>One bounded interpreter per invocation. Only primitive values cross the script boundary.</summary>
public sealed class ScriptRuntime(HttpClient client) : IPluginRuntime
{
    private const int Limit = 1024 * 1024;
    private static Uri Address(string value)
    {
        if (!AddonStreamProvider.TryGetDirectUrl(value, out var url)) throw Invalid();
        return new Uri(url);
    }

    public void ValidateSettings(string json)
    {
        try
        {
            if (json.Length > 16384) throw Invalid();
            using var parsed = JsonDocument.Parse(json, new() { MaxDepth = 12, AllowDuplicateProperties = false });
            if (parsed.RootElement.ValueKind != JsonValueKind.Object) throw Invalid();
        }
        catch (JsonException) { throw new StreamDiscoveryException("Use a JSON object for script settings."); }
    }

    public async Task<PluginRepository> ReadAsync(string url, CancellationToken ct)
    {
        try
        {
            var manifest = Address(url);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(35));
            var token = timeout.Token;
            using var json = JsonDocument.Parse(await ReadTextAsync(manifest, token).ConfigureAwait(false));
            var root = json.RootElement;
            var list = root.GetProperty("scrapers");
            if (list.GetArrayLength() is 0 or > 64) throw Invalid();
            var items = new List<Scraper>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var total = 0;
            foreach (var item in list.EnumerateArray())
            {
                var id = Required(item, "id");
                if (!ids.Add(id)) throw Invalid();
                var name = Required(item, "name");
                var file = Address(new Uri(manifest, Required(item, "filename").TrimStart('/')).AbsoluteUri);
                if (!file.GetLeftPart(UriPartial.Authority).Equals(manifest.GetLeftPart(UriPartial.Authority),
                    StringComparison.OrdinalIgnoreCase)) throw Invalid();
                var code = await ReadTextAsync(file, token).ConfigureAwait(false);
                total += code.Length;
                if (total > 4 * Limit) throw Invalid();
                var enabled = !item.TryGetProperty("enabled", out var value) || value.GetBoolean();
                var types = item.TryGetProperty("supportedTypes", out var kinds)
                    ? kinds.EnumerateArray().Select(t => t.GetString() ?? "").ToArray() : ["movie", "tv"];
                items.Add(new(id, name, code, types, enabled));
            }
            return new(manifest.AbsoluteUri, Required(root, "name"), Required(root, "version"), items.ToArray());
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { throw Invalid(); }
    }

    private static string Required(JsonElement item, string name) =>
        item.GetProperty(name).GetString()?.Trim() is { Length: > 0 and <= 1024 } text ? text : throw Invalid();

    private async Task<string> ReadTextAsync(Uri uri, CancellationToken ct)
    {
        using var response = await client.GetAsync(uri, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > Limit) throw Invalid();
        var code = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return code.Length is > 0 and <= Limit ? code : throw Invalid();
    }

    public Task<IReadOnlyList<StreamOption>> RunAsync(Scraper script, ScriptQuery query, CancellationToken ct) =>
        Task.Run(async () =>
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stop.CancelAfter(TimeSpan.FromSeconds(15));
            var token = stop.Token;
            var remaining = 16;
            async Task<string> Fetch(string url, string options)
            {
                if (Interlocked.Decrement(ref remaining) < 0 || options.Length > 65536) throw Invalid();
                using var args = JsonDocument.Parse(options);
                var root = args.RootElement;
                var verb = root.TryGetProperty("method", out var method) ? method.GetString()?.ToUpperInvariant() : "GET";
                if (verb is not ("GET" or "POST" or "HEAD")) throw Invalid();
                using var request = new HttpRequestMessage(new HttpMethod(verb), Address(url));
                if (verb == "POST" && root.TryGetProperty("body", out var body))
                    request.Content = new StringContent(body.GetString() ?? "", Encoding.UTF8);
                if (root.TryGetProperty("headers", out var headers))
                {
                    foreach (var header in headers.EnumerateObject())
                    {
                        switch (header.Name.ToLowerInvariant())
                        {
                            case "accept": case "user-agent": case "accept-language":
                                request.Headers.Add(header.Name, header.Value.GetString()); break;
                            case "content-type" when request.Content != null:
                                request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(header.Value.GetString()!); break;
                        }
                    }
                }
                using var response = await client.SendAsync(request, token).ConfigureAwait(false);
                if (response.Content.Headers.ContentLength > Limit) throw Invalid();
                var text = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                if (text.Length > Limit) throw Invalid();
                return JsonSerializer.Serialize(new { status = (int)response.StatusCode, ok = response.IsSuccessStatusCode, text });
            }

            try
            {
                ValidateSettings(script.Settings);
                using var engine = new Engine(options => options.LimitMemory(32 * Limit).LimitRecursion(64)
                    .MaxStatements(500000).CancellationToken(token).DisableStringCompilation());
                engine.SetValue("__fetch", (Func<string, string, Task<string>>)Fetch);
                engine.SetValue("__settings", script.Settings);
                engine.SetValue("__args", JsonSerializer.Serialize(new object?[]
                {
                    query.TmdbId.ToString(System.Globalization.CultureInfo.InvariantCulture), query.Type, query.Season, query.Episode
                }));
                var value = await engine.EvaluateAsync(Preamble + "\n" + script.Code + "\n;" + Invoke,
                    "plugin.js", token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var result = value.AsString();
                if (result.Length > Limit) throw Invalid();
                using var payload = JsonDocument.Parse(result);
                var streams = new List<StreamOption>();
                foreach (var item in payload.RootElement.EnumerateArray().Take(200))
                {
                    if (!AddonStreamProvider.TryGetDirectUrl(Label(item, "url"), out var direct)) continue;
                    var title = Label(item, "title") ?? script.Name;
                    var details = string.Join(" · ", new[] { Label(item, "provider") ?? script.Name,
                        Label(item, "quality") }.Where(v => v != null));
                    streams.Add(new(title, details, direct));
                }
                return (IReadOnlyList<StreamOption>)streams;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                ct.ThrowIfCancellationRequested();
                throw new StreamDiscoveryException("The plugin did not return usable streams.");
            }
            finally { stop.Cancel(); }
        }, ct);

    private static string? Label(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var field) &&
        field.ValueKind == JsonValueKind.String && field.GetString() is { Length: > 0 } value &&
        (name == "url" || value.Length <= 512 && !value.Contains("://")) ? value : null;

    private const string Preamble = """
        var module = { exports: {} }, exports = module.exports;
        var SCRAPER_SETTINGS = JSON.parse(__settings);
        var console = { log(){}, warn(){}, error(){}, debug(){}, info(){} };
        async function fetch(url, options) {
            const value = JSON.parse(await __fetch(String(url), JSON.stringify(options || {})));
            return { ok: value.ok, status: value.status, text: async () => value.text,
                     json: async () => JSON.parse(value.text) };
        }
        """;
    private const string Invoke = """
        (async function() {
            const args = JSON.parse(__args).map(v => v === null ? undefined : v);
            return JSON.stringify(await (module.exports.getStreams || globalThis.getStreams)(...args) || []);
        })()
        """;

    private static StreamDiscoveryException Invalid() => new("Check the repository manifest, script origin and settings.");
}

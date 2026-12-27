namespace Nuvio.Domain.Debrid;

/// <summary>Only the content hash is sent to a cache provider. Never forward private tracker queries.</summary>
public static class CachedVideo
{
    public static string? Hash(string value)
    {
        var hash = value.Trim();
        if (hash.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase))
        {
            var topic = hash[8..].Split('&').FirstOrDefault(t => t.StartsWith("xt=urn:btih:", StringComparison.OrdinalIgnoreCase));
            if (topic == null) return null;
            hash = topic[12..];
        }
        return hash.Length == 40 && hash.All(char.IsAsciiHexDigit) ? hash.ToLowerInvariant() : null;
    }
}

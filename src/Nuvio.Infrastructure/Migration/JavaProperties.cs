using System.Globalization;
using System.Text;
using Nuvio.Domain.Migration;

namespace Nuvio.Infrastructure.Migration;

/// <summary>Properties.load(InputStream) uses Latin-1 and UTF-16 escapes. Patch only the last matching key.</summary>
internal sealed class JavaProperties(byte[] bytes)
{
    private readonly string text = Encoding.Latin1.GetString(bytes);
    private static bool Space(char c) => c is ' ' or '\t' or '\f';

    public string? Read(string key) => Find(key)?.Value;

    public byte[] Set(string key, string value)
    {
        var match = Find(key);
        if (match?.Value == value) return bytes;
        var property = new StringBuilder(key).Append('=');
        foreach (char c in value)
        {
            switch (c)
            {
                case '\\': case '=': case ':': case '#': case '!': property.Append('\\').Append(c); break;
                case '\n': property.Append("\\n"); break;
                case '\r': property.Append("\\r"); break;
                case '\t': property.Append("\\t"); break;
                case '\f': property.Append("\\f"); break;
                default:
                    if (c < ' ' || c > '~') property.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    else property.Append(c);
                    break;
            }
        }
        // The caller supplies compact JSON, a protected value or a known token. Leave other physical lines untouched.
        var result = match is { } row
            ? text[..row.Start] + property + text[row.End..]
            : text + (text.Length > 0 ? "\n\n" : "") + property + "\n";
        return Encoding.Latin1.GetBytes(result);
    }

    // Kotlin removes the key for an unset optional value. Dropping only the last definition
    // would unexpectedly restore an older value on the next Properties.load.
    public byte[] Remove(string key)
    {
        var kept = new StringBuilder();
        var position = 0;
        Find(key, (start, next) =>
        {
            kept.Append(text, position, start - position);
            position = next;
        });
        return position == 0 ? bytes : Encoding.Latin1.GetBytes(kept.Append(text, position, text.Length - position).ToString());
    }

    private (string Value, int Start, int End)? Find(string key, Action<int, int>? onMatch = null)
    {
        (string Value, int Start, int End)? last = null;
        int offset = 0;
        while (offset < text.Length)
        {
            int start = offset, end;
            var line = new StringBuilder();
            do
            {
                while (offset < text.Length && Space(text[offset])) offset++;
                var first = offset;
                while (offset < text.Length && text[offset] is not ('\n' or '\r')) offset++;
                end = offset;
                if (offset < text.Length && text[offset] == '\r') offset++;
                if (offset < text.Length && text[offset] == '\n') offset++;
                if (line.Length == 0 && first < end && text[first] is '#' or '!') break;
                var slash = end;
                while (slash > first && text[slash - 1] == '\\') slash--;
                var continued = (end - slash) % 2 == 1;
                line.Append(text, first, end - first - (continued ? 1 : 0));
                if (!continued) break;
            } while (offset < text.Length);
            if (line.Length == 0) continue;

            var logical = line.ToString().AsSpan();
            int i = 0;
            while (i < logical.Length && !Space(logical[i]) && logical[i] is not (':' or '='))
            {
                if (logical[i] == '\\' && i + 1 < logical.Length) i++;
                i++;
            }
            if (Unescape(logical[..i]) != key) continue;
            while (i < logical.Length && Space(logical[i])) i++;
            if (i < logical.Length && logical[i] is ':' or '=') i++;
            while (i < logical.Length && Space(logical[i])) i++;
            last = (Unescape(logical[i..]), start, end);
            onMatch?.Invoke(start, offset);
        }
        return last;
    }

    private static string Unescape(ReadOnlySpan<char> input)
    {
        var result = new StringBuilder(input.Length);
        for (int i = 0; i < input.Length; i++)
        {
            if (input[i] != '\\') { result.Append(input[i]); continue; }
            if (++i == input.Length) break;
            if (input[i] == 'u')
            {
                if (i + 4 >= input.Length || !ushort.TryParse(input.Slice(i + 1, 4),
                        NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
                    throw new MigrationException("Malformed Unicode escape in copied properties.");
                result.Append((char)code);
                i += 4;
            }
            else result.Append(input[i] switch
            {
                't' => '\t', 'n' => '\n', 'r' => '\r', 'f' => '\f', var c => c
            });
        }
        return result.ToString();
    }
}

using System.Text.RegularExpressions;

namespace Nuvio.Infrastructure.Metadata;

/// <summary>Join acting credits by their linked English article, never by the displayed title.</summary>
public static partial class WikipediaFilmography
{
    public static async Task<(long? PageId, IReadOnlyDictionary<string, string> Roles)> ReadAsync(
        HttpClient client, string article, CancellationToken ct)
    {
        var page = await WikipediaCast.ReadPageAsync(client, article, ct).ConfigureAwait(false);
        if (page == null) return (null, new Dictionary<string, string>());
        var roles = ReadTables(page.Value.Source).Distinct().GroupBy(row => row.Key, StringComparer.Ordinal)
            .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.Single().Role, StringComparer.Ordinal);
        return (roles.Count == 0 ? null : page.Value.PageId, roles);
    }

    private static IEnumerable<(string Key, string Role)> ReadTables(string source)
    {
        using var reader = new StringReader(source);
        bool filmography = false, acting = false, table = false;
        var cells = new List<string>();
        var spans = new Dictionary<int, (int Left, string Text)>();
        int title = -1, role = -1, remaining = 1000;
        while (reader.ReadLine()?.Trim() is { } line)
        {
            if (line.StartsWith("==", StringComparison.Ordinal))
            {
                table = false;
                var section = line.Trim('=').Trim().ToLowerInvariant();
                var performance = section is "film" or "films" or "television" or "acting" or "as actor" or "as actress"
                    or "as an actor" or "as an actress";
                if (!line.StartsWith("===", StringComparison.Ordinal))
                    acting = filmography = performance || section is "filmography" or "selected filmography" or "acting credits";
                else acting = performance;
            }
            if (!filmography || !acting) continue;
            if (line.StartsWith("{|", StringComparison.Ordinal) && line.Contains("wikitable"))
            {
                table = true;
                cells.Clear();
                spans.Clear();
                title = role = -1;
            }
            if (!table) continue;
            if (line.StartsWith("|+", StringComparison.Ordinal))
            {
                table = line[2..].Trim().ToLowerInvariant() is "film" or "films" or "television" or "acting roles";
                continue;
            }
            if (line.StartsWith("|-", StringComparison.Ordinal) || line.StartsWith("|}", StringComparison.Ordinal))
            {
                if (--remaining < 0) yield break;
                table = line[1] != '}';
                if (cells.Count == 0) continue;
                FillSpans();
                if (role < 0)
                {
                    title = cells.FindIndex(c => c.Equals("Title", StringComparison.OrdinalIgnoreCase));
                    role = cells.FindIndex(c => c.ToLowerInvariant() is "role" or "roles" or "role(s)" or "character" or "characters");
                    table &= title >= 0 && role > title;
                }
                else if (cells.Count > role && LinkedTitle(cells[title]) is { } key &&
                    WikipediaCast.Label(cells[role]) is { } character && character.ToLowerInvariant() is not
                        ("director" or "writer" or "producer" or "executive producer" or "screenwriter" or "tba" or "unknown"))
                    yield return (key, character);
                cells.Clear();
                continue;
            }
            if (line.Length == 0 || line[0] is not ('!' or '|')) continue;
            if (line.Length > 4096 || line.Contains("colspan", StringComparison.OrdinalIgnoreCase))
            {
                table = false;
                continue;
            }
            foreach (var cell in line[1..].Split(line[0] == '!' ? "!!" : "||", StringSplitOptions.TrimEntries))
            {
                FillSpans();
                var separator = cell.IndexOf('|');
                var attributes = separator > 0 && cell[..separator].Contains('=') ? cell[..separator] : "";
                var text = attributes.Length == 0 ? cell : cell[(separator + 1)..].Trim();
                if (int.TryParse(RowSpan().Match(attributes).Groups[1].Value, out var count) && count > 1)
                    spans[cells.Count] = (count - 1, text);
                cells.Add(text);
                if (cells.Count > 32) { table = false; break; }
            }
        }

        // A year, director or character may occupy several rows. Fill occupied columns
        // before consuming the next explicit cell so language or notes never become roles.
        void FillSpans()
        {
            while (spans.Remove(cells.Count, out var span))
            {
                if (span.Left > 1) spans[cells.Count] = (span.Left - 1, span.Text);
                cells.Add(span.Text);
            }
        }
    }

    [GeneratedRegex("""\browspan\s*=\s*["']?([0-9]{1,3})\b""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RowSpan();

    private static string? LinkedTitle(string text)
    {
        text = text.Trim('\'');
        if (!text.StartsWith("[[", StringComparison.Ordinal) || !text.EndsWith("]]", StringComparison.Ordinal)) return null;
        var parts = text[2..^2].Split('|', StringSplitOptions.TrimEntries);
        return parts.Length <= 2 ? WikipediaCast.TitleKey(parts[0]) : null;
    }
}

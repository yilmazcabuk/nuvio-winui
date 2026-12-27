namespace Nuvio.Domain.Settings;

public static class SearchHistory
{
    private const int Limit = 10;

    public static IReadOnlyList<string> Normalize(IEnumerable<string?> queries) => queries
        .Select(query => query?.Trim())
        .OfType<string>()
        .Where(query => query.Length is >= 2 and <= 128 && !query.Any(char.IsControl))
        .Distinct(StringComparer.Ordinal)
        .Take(Limit)
        .ToArray();
}

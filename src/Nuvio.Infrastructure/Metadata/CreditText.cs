using System.Net;
using Nuvio.Domain.Metadata;

namespace Nuvio.Infrastructure.Metadata;

internal static class CreditText
{
    // Some catalogs embed HTML entities in JSON. Validate the decoded label before
    // it becomes a lookup key, keeping provider IDs and artwork URLs untouched.
    internal static string? Decode(string? value)
    {
        // Allow one extra layer when an add-on has escaped an already encoded label.
        var text = value;
        for (var pass = 0; pass < 2 && text?.Contains('&') == true; pass++)
            text = WebUtility.HtmlDecode(text);
        text = text?.Trim();
        return text is { Length: > 0 } && !text.Contains("://") && !text.Any(char.IsControl) ? text : null;
    }

    internal static TitleDetails Restore(TitleDetails data)
    {
        // Older snapshots can contain different encodings of the same person.
        // Repair both sides before the normal details overlay matches the profiles.
        static bool Encoded(string? value) => value?.Contains('&') == true;
        if (!data.Cast.Any(Encoded) && !data.Directors.Any(Encoded) &&
            !data.CreditProfiles.Any(p => p != null && (Encoded(p.Name) || Encoded(p.Character)))) return data;

        static string[] Names(string[] names) => names.Select(Decode).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return data with
        {
            Cast = Names(data.Cast),
            Directors = Names(data.Directors),
            CreditProfiles = data.CreditProfiles.Select(p => p != null && Decode(p.Name) is { } name
                ? p with { Name = name, Character = Decode(p.Character) } : null).OfType<CreditProfile>().ToArray()
        };
    }
}

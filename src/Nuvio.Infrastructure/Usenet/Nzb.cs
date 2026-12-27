using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Nuvio.Domain.Library;

namespace Nuvio.Infrastructure.Usenet;

internal sealed record Nzb(string[] Parts, string Identity)
{
    public static Nzb Read(byte[] xml)
    {
        using var stream = new MemoryStream(xml);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 4 * 1024 * 1024
        });
        var root = XDocument.Load(reader).Root;
        if (root?.Name.LocalName != "nzb") throw new InvalidDataException();
        var ns = root.Name.Namespace;
        var videos = root.Elements(ns + "file").Where(file => Video((string?)file.Attribute("subject")))
            .Select(file => file.Element(ns + "segments")?.Elements(ns + "segment").ToArray())
            .OfType<XElement[]>().Where(parts => parts.Length is > 0 and <= 50000)
            .OrderByDescending(parts => parts.Sum(item => (long?)item.Attribute("bytes") ?? 0));
        var segments = videos.FirstOrDefault() ?? throw new InvalidDataException();
        var parts = segments.OrderBy(part => (int?)part.Attribute("number")).Select((part, i) =>
        {
            var id = part.Value.Trim();
            if ((int?)part.Attribute("number") != i + 1 || id.Length is 0 or > 250 ||
                id.Any(c => c is < '!' or > '~' or '<' or '>')) throw new InvalidDataException();
            return id;
        }).ToArray();
        var identity = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(string.Join('\n', parts))));
        return new(parts, identity);
    }

    private static bool Video(string? subject)
    {
        if (subject == null) return false;
        var parts = subject.Split('"');
        return parts.Length >= 3 ? LocalVideo.Supports(Path.GetExtension(parts[1])) :
            subject.Split(' ').Any(name => LocalVideo.Supports(Path.GetExtension(name)));
    }
}

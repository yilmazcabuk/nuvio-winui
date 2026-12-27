using System.Diagnostics;
using Nuvio.Application.Downloads;

namespace Nuvio.Windows.Downloads;

public static class DownloadFolder
{
    public static void Reveal(string directory)
    {
        var folder = new DirectoryInfo(directory);
        if (!folder.Exists || !Path.IsPathFullyQualified(directory) ||
            !folder.Name.StartsWith("downloads-", StringComparison.Ordinal) ||
            !int.TryParse(folder.Name.AsSpan("downloads-".Length), out _))
            throw Unavailable();
        for (DirectoryInfo? current = folder; current != null; current = current.Parent)
            if (current.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw Unavailable();
        using var browser = Process.Start(new ProcessStartInfo(folder.FullName) { UseShellExecute = true, Verb = "open" });
    }

    private static DownloadException Unavailable() => new("The downloads folder is unavailable.");
}

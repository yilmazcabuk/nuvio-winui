using System.Text.Json;

namespace Nuvio.Windows.Integration;

internal static class LocalState
{
    private const int Limit = 64 * 1024;
    public static T? Load<T>(string path) where T : class
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > Limit || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            using var stream = File.OpenRead(path);
            if (stream.Length > Limit) return null;
            return JsonSerializer.Deserialize<T>(stream);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static void Save<T>(string path, T value)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(value);
        if (json.Length > Limit) throw new IOException("The local settings file is too large.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var output = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(json);
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}

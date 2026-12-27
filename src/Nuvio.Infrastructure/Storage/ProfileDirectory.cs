using System.Security.Cryptography;
using System.Text;

namespace Nuvio.Infrastructure.Storage;

public static class ProfileDirectory
{
    public static string ForAccount(string root, string server, string userId, string profileId)
    {
        // Hash each segment independently. Profile slots can be reassigned to different people.
        return Path.Combine(root, Key(server), Key(userId), Key(profileId));
    }

    private static string Key(string identity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identity);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }
}

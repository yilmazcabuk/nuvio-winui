using Nuvio.Infrastructure.Storage;

namespace Nuvio.Tests.Library;

public sealed class ProfileDirectoryTests
{
    [Fact]
    public void AccountsRemainIsolatedEvenWhenTheServerRecyclesSlots()
    {
        string DirectoryFor(string server, string user, string profile) =>
            ProfileDirectory.ForAccount("preview", server, user, profile);
        var original = DirectoryFor("https://example.test", "u1", "p1");
        Assert.NotEqual(original, DirectoryFor("https://example.test", "u1", "p2"));
        Assert.NotEqual(original, DirectoryFor("https://example.test", "u2", "p1"));
        Assert.NotEqual(original, DirectoryFor("https://elsewhere.test", "u1", "p1"));
        Assert.StartsWith("preview" + Path.DirectorySeparatorChar, DirectoryFor("..", "..", "/"), StringComparison.Ordinal);
    }
}

namespace Nuvio.Domain.Cloud;

public enum CloudProvider { Torbox, Premiumize }
public enum CloudKind { Torrent, Usenet, WebDownload, File, Cached }

public sealed record CloudFile(CloudProvider Provider, CloudKind Kind, string ItemId, string FileId,
    string Collection, string Name, long? Size)
{
    public string StableKey => $"{Provider.ToString().ToLowerInvariant()}:{Kind}:{ItemId.Length}:{ItemId}:{FileId}";
    public override string ToString() => Name;
}

public sealed record CloudAccount(CloudProvider Provider, Guid Connection, string Token, CloudFile[] Files,
    string? Selected = null)
{
    public override string ToString() => Provider.ToString();
}

public sealed record CloudData(CloudProvider Current, CloudAccount[] Accounts,
    bool LibraryEnabled = true, bool ResolvingEnabled = false)
{
    public CloudAccount? Find(CloudProvider provider) => Accounts.FirstOrDefault(item => item.Provider == provider);

    public CloudData Set(CloudAccount account) => this with
    {
        Current = account.Provider,
        Accounts = [.. Accounts.Where(item => item.Provider != account.Provider), account]
    };

    public CloudData Remove(CloudProvider provider)
    {
        var remaining = Accounts.Where(item => item.Provider != provider).ToArray();
        return remaining.Length == 0 ? new(provider, []) : this with { Current = remaining[0].Provider, Accounts = remaining };
    }
}

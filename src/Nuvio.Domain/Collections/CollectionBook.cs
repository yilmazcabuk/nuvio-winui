using Nuvio.Domain.Accounts;

namespace Nuvio.Domain.Collections;

public sealed record CollectionSource(string Provider, string Id, string? MediaType = null,
    string? CatalogId = null, string? Genre = null, string? Sort = null, Dictionary<string, string>? Filters = null)
{
    public override string ToString() => Provider;
}

public sealed record MediaFolder(Guid Id, string Name, LibraryTitle[] Items, CollectionSource[] Sources)
{
    public override string ToString() => Name;

    public IEnumerable<LibraryTitle> Resolve(Func<CollectionSource, IEnumerable<LibraryTitle>> lookup) =>
        Items.Concat(Sources.SelectMany(source => lookup(source).Where(title =>
            (source.MediaType == null || title.CatalogType() == source.MediaType) &&
            (source.Genre == null || title.Genres.Contains(source.Genre, StringComparer.OrdinalIgnoreCase)))))
        .DistinctBy(title => title.CatalogKey());
}

public sealed record MediaCollection(Guid Id, string Name, MediaFolder[] Folders)
{
    public override string ToString() => Name;
}

public sealed record CollectionBook(MediaCollection[] Collections)
{
    public static CollectionBook Empty { get; } = new([]);

    public CollectionBook Validate()
    {
        var ids = new HashSet<Guid>();
        void Check(Guid id, string name)
        {
            if (id == Guid.Empty || !ids.Add(id) || string.IsNullOrWhiteSpace(name) || name.Length > 128)
                throw Invalid();
        }
        foreach (var collection in Collections)
        {
            if (collection == null) throw Invalid();
            Check(collection.Id, collection.Name);
            foreach (var folder in collection.Folders)
            {
                if (folder == null) throw Invalid();
                Check(folder.Id, folder.Name);
                if (folder.Items.Any(t => t == null || t.CatalogKey() == null || string.IsNullOrWhiteSpace(t.ContentId)) ||
                    folder.Items.DistinctBy(t => t.CatalogKey()).Count() != folder.Items.Length ||
                    folder.Sources.Any(s => s == null || string.IsNullOrWhiteSpace(s.Provider) ||
                        string.IsNullOrWhiteSpace(s.Id))) throw Invalid();
            }
        }
        return this;
    }

    public CollectionBook Replace(MediaCollection value) => this with
    {
        Collections = Collections.Any(c => c.Id == value.Id)
            ? Collections.Select(c => c.Id == value.Id ? value : c).ToArray() : [.. Collections, value]
    };

    public static T[] Move<T>(T[] items, int from, int to)
    {
        if (from == to || (uint)from >= items.Length || (uint)to >= items.Length) return items;
        var ordered = items.ToList();
        ordered.RemoveAt(from);
        ordered.Insert(to, items[from]);
        return ordered.ToArray();
    }

    private static InvalidDataException Invalid() => new("Invalid collection or folder.");
}

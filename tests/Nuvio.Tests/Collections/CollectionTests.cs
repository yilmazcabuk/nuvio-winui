using Nuvio.Application.Collections;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Collections;
using Nuvio.Infrastructure.Storage;
using Nuvio.Windows.Accounts;

namespace Nuvio.Tests.Collections;

public sealed class CollectionTests
{
    [Fact]
    public async Task ProtectedProfileRestoresOrderContentsAndDefinitions()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var store = new ProtectedProfileSnapshot<CollectionBook>(temp.FullName, "collections",
                DpapiProtector.Protect, DpapiProtector.Unprotect);
            var edit = new EditCollections(store);
            var first = new LibraryTitle("m", "movie", "Moon");
            var second = new LibraryTitle("s", "series", "Mars");
            var source = new CollectionSource("addon", "private-manifest", "movie", "new", "Sci-Fi");
            var folder = new MediaFolder(Guid.NewGuid(), "Space", [first, second],
                [source, new("tmdb", "trending", Filters: new() { ["year"] = "2025" })]);
            var group = new MediaCollection(Guid.NewGuid(), "Weekend", [folder, new(Guid.NewGuid(), "Empty", [], [])]);
            var changed = edit.Current.Replace(group).Replace(new(Guid.NewGuid(), "Family", []));
            changed = changed with { Collections = CollectionBook.Move(changed.Collections, 0, 1) };
            await edit.ApplyAsync(edit.Current, changed, default);
            var restored = new EditCollections(store);
            await restored.LoadAsync(default);
            var book = restored.Current;
            Assert.Equal(["Family", "Weekend"], book.Collections.Select(c => c.Name));
            var loaded = book.Collections[1].Folders[0];
            Assert.Equal(source, loaded.Sources[0]);
            Assert.Equal("2025", loaded.Sources[1].Filters!["year"]);
            Assert.Equal(["s", "m"], CollectionBook.Move(loaded.Items, 1, 0).Select(item => item.ContentId));
            Assert.Equal(["m", "s", "next"], loaded.Resolve(_ => [first, new("next", "movie", "Orbit")
                { Genres = ["Sci-Fi"] }]).Select(t => t.ContentId));
            Assert.DoesNotContain("private-manifest", await File.ReadAllTextAsync(Path.Combine(temp.FullName, "collections.bin")));
            var bad = new CollectionBook([group, group]);
            await Assert.ThrowsAsync<InvalidDataException>(() => restored.ApplyAsync(book, bad, default));
            Assert.Same(book, restored.Current);
            Assert.Throws<InvalidDataException>(() => new CollectionBook([group with { Id = Guid.Empty }]).Validate());
        }
        finally { temp.Delete(true); }
    }
}

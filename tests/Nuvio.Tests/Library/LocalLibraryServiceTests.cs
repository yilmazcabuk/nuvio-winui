using Nuvio.Application.Library;
using Nuvio.Domain.Library;

namespace Nuvio.Tests.Library;

public sealed class LocalLibraryServiceTests
{
    [Fact]
    public async Task ServiceRejectsAnUnsupportedExtensionBeforePersisting()
    {
        var store = new FakeLibrary(".exe");
        var service = new LocalLibraryService(store);
        await Assert.ThrowsAsync<ArgumentException>(() => service.AddAsync(2, "selection"));
        Assert.Null(store.Added);
    }

    [Fact]
    public async Task EditsUseCanonicalPathsWithinTheRequestedProfile()
    {
        var store = new FakeLibrary(".MKV");
        var service = new LocalLibraryService(store);
        var added = await service.AddAsync(2, "selection");
        Assert.Equal(new LocalVideo("canonical", "A film"), added);
        Assert.Equal((2, added), store.Added);
        await service.RemoveAsync(2, "selection");
        Assert.Equal((2, "canonical"), store.Removed);
    }

    private sealed class FakeLibrary(string extension) : ILocalLibraryStore
    {
        public (int, LocalVideo)? Added { get; private set; }
        public (int, string)? Removed { get; private set; }

        public (string FullPath, string Title, string Extension) DescribePath(string path) =>
            ("canonical", "A film", extension);

        public Task<LocalVideo> AddIfMissingAsync(int profileId, LocalVideo video, CancellationToken ct)
        {
            Added = (profileId, video);
            return Task.FromResult(video);
        }

        public Task RemoveReferenceAsync(int profileId, string path, CancellationToken ct)
        {
            Removed = (profileId, path);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<LocalVideo>> ReadAsync(int profileId, CancellationToken ct) =>
            throw new NotSupportedException();
    }
}

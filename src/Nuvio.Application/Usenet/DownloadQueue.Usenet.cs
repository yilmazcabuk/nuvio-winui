using Nuvio.Domain.Downloads;
using Nuvio.Domain.Usenet;

namespace Nuvio.Application.Downloads;

public interface IUsenetEngine : IDownloadEngine
{
    string Encode(UsenetSource source);
}

public sealed partial class DownloadQueue
{
    public Task<Guid> AddUsenetAsync(string title, UsenetSource source, CancellationToken ct = default)
    {
        var engine = (IUsenetEngine)Engine(DownloadKind.Usenet);
        return AddAsync(Standalone(title), engine.Encode(source), null, DownloadKind.Usenet, ct);
    }
}

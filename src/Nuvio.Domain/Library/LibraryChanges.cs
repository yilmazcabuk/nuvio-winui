using Nuvio.Domain.Accounts;

namespace Nuvio.Domain.Library;

public sealed record LibrarySnapshot(IReadOnlyList<LibraryTitle> Items, long Cursor);
public sealed record LibraryDelta(long EventId, string Operation, LibraryTitle Item);
public sealed record LibraryDeltaPage(IReadOnlyList<LibraryDelta> Events, long NextCursor, bool HasMore);

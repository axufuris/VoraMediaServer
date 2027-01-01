using System.Collections.Concurrent;

namespace Vora.Application.Books.Details;

public interface ICatalogRetries
{
    void Wait(Guid libraryId, DateTime untilUtc);
    IReadOnlyList<Guid> TakeDue(DateTime nowUtc);
}

public sealed class CatalogRetries : ICatalogRetries
{
    private readonly ConcurrentDictionary<Guid, DateTime> _waiting = new();

    public void Wait(Guid libraryId, DateTime untilUtc) =>
        _waiting.AddOrUpdate(libraryId, untilUtc, (_, known) => known < untilUtc ? known : untilUtc);

    public IReadOnlyList<Guid> TakeDue(DateTime nowUtc) =>
        _waiting.Where(entry => entry.Value <= nowUtc && _waiting.TryRemove(entry)).Select(entry => entry.Key).ToList();
}

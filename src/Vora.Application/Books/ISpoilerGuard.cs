namespace Vora.Application.Books;

public interface ISpoilerGuard
{
    Task<HashSet<Guid>> FindHiddenAsync(Guid? profileId, IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken = default);
}

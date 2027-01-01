using Vora.Plugins.Dtos;

namespace Vora.Plugins.Interfaces;

public interface IBookMetadataProvider : IVoraPlugin
{
    CatalogCredit Credit { get; }
    Task<bool> IsConfiguredAsync(CancellationToken cancellationToken = default);
    Task<CatalogAnswer<BookMetadata>> FindBookAsync(BookQuery query, CancellationToken cancellationToken = default);
    Task<CatalogAnswer<IReadOnlyList<BookMetadata>>> SearchBooksAsync(BookQuery query, CancellationToken cancellationToken = default);
    Task<CatalogAnswer<BookAuthorMetadata>> GetAuthorAsync(string providerId, string? region = null, CancellationToken cancellationToken = default);
    Task<CatalogAnswer<BookChapterList>> GetChaptersAsync(string asin, string? region = null, CancellationToken cancellationToken = default)
        => Task.FromResult(CatalogAnswer<BookChapterList>.NotFound());
}

using Vora.Domain.Entities.Books;
using Vora.Domain.Enums;

namespace Vora.Application.Books.ReadAlong;

public sealed record ReadAlongPair
{
    public required Guid EbookId { get; init; }
    public required Guid AudiobookId { get; init; }
    public required string Title { get; init; }
    public string? Narrators { get; init; }
    public bool IsAbridged { get; init; }
    public bool IsAllowed { get; init; }
    public bool SaveBesideBook { get; init; }
    public long BookBytes { get; init; }
    public long AudioBytes { get; init; }
    public ReadAlongAsset? Asset { get; init; }

    public bool HasChanged => Asset is { } made && (made.BookBytes != BookBytes || made.AudioBytes != AudioBytes);
}

public interface IReadAlongRepository
{
    Task<List<ReadAlongPair>> ListAsync(Guid? bookId = null, CancellationToken cancellationToken = default);
    Task<ReadAlongPair?> FindAsync(Guid ebookId, Guid audiobookId, CancellationToken cancellationToken = default);
    Task SaveAsync(ReadAlongAsset asset, CancellationToken cancellationToken = default);
    Task ForgetAttemptsAsync(Guid? ebookId = null, Guid? audiobookId = null, CancellationToken cancellationToken = default);
    Task<List<string>?> GetEbookPathsAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task ForgetFilesBesideBooksAsync(Guid libraryId, CancellationToken cancellationToken = default);
}

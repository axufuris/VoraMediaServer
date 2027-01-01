namespace Vora.Application.Books.Scanning;

public interface IBookScanRepository
{
    Task<List<KnownBookFile>> GetKnownFilesAsync(Guid libraryId);
    Task<SavedBook> SaveAsync(AudiobookScanRecord record, CancellationToken cancellationToken = default);
}

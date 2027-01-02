namespace Vora.Application.Books.Scanning;

public interface IBookScanRepository
{
    Task<List<KnownBookFile>> GetKnownFilesAsync(Guid libraryId);
    Task<List<Guid>> GetLibrariesReadBeforeAsync(DateTime moment, CancellationToken cancellationToken = default);
    Task<List<Guid>> GetLibrariesAsync(CancellationToken cancellationToken = default);
    Task<SavedBook> SaveAsync(AudiobookScanRecord record, CancellationToken cancellationToken = default);
    Task<SavedBook> SaveAsync(EbookScanRecord record, CancellationToken cancellationToken = default);
    Task<List<UnreadableBookFile>> GetUnreadableFilesAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task SaveUnreadableFileAsync(Guid libraryId, UnreadableBookFile file, CancellationToken cancellationToken = default);
    Task ForgetUnreadableFilesAsync(Guid libraryId, IReadOnlyCollection<string> filePaths, CancellationToken cancellationToken = default);
}

using Vora.Application.Media;
using Vora.Domain.Entities.ReaderApps;

namespace Vora.Application.ReaderApps;

public sealed record ReaderAppItem(Guid Id, string? Overview, string? Language, string? Publisher, IReadOnlyList<ReaderAppItemFile> Files);

public sealed record ReaderAppItemFile(Guid Id, string Path, string Container, long SizeBytes);

public sealed record ReaderAppItemFiles(string Title, IReadOnlyList<ReaderAppItemFile> Files);

public sealed record RecognisedFile(Guid ItemId, bool IsComic, Guid FileId, string Path, string Container);

public sealed record FileToRecognise(Guid FileId, string Path, long SizeBytes);

public interface IReaderAppRepository
{
    Task<List<ReaderAppKey>> GetKeysAsync(Guid profileId, CancellationToken cancellationToken = default);
    Task<ReaderAppKey?> GetKeyByHashAsync(string keyHash, CancellationToken cancellationToken = default);
    Task AddKeyAsync(ReaderAppKey key, CancellationToken cancellationToken = default);
    Task<bool> RemoveKeyAsync(Guid profileId, Guid keyId, CancellationToken cancellationToken = default);
    Task MarkKeyUsedAsync(Guid keyId, DateTime at, string? from, CancellationToken cancellationToken = default);

    Task<Dictionary<Guid, ReaderAppItem>> GetItemsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken = default);
    Task<ReaderAppItemFiles?> GetFilesAsync(Guid itemId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ReaderAppItemFile?> GetFileAsync(Guid itemId, Guid fileId, MediaAccessFilter access, CancellationToken cancellationToken = default);

    Task<RecognisedFile?> FindByDocumentAsync(string document, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<FileToRecognise>> GetFilesToRecogniseAsync(CancellationToken cancellationToken = default);
    Task SaveFingerprintAsync(ReaderAppFile file, CancellationToken cancellationToken = default);

    Task<ReaderAppPlace?> GetPlaceAsync(Guid profileId, string document, CancellationToken cancellationToken = default);
    Task SavePlaceAsync(ReaderAppPlace place, CancellationToken cancellationToken = default);
}

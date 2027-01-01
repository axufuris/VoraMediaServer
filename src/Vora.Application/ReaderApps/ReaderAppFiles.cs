using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Application.Media;
using Vora.Application.Tasks;
using Vora.Domain.Entities.ReaderApps;

namespace Vora.Application.ReaderApps;

public interface IReaderAppFiles
{
    Task<RecognisedFile?> FindAsync(string document, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task RecogniseAsync(Guid fileId, string path, CancellationToken cancellationToken = default);
    Task RecogniseAllAsync(CancellationToken cancellationToken = default);
}

public sealed class ReaderAppFiles(IReaderAppRepository repository, ITaskQueueManager tasks, IMemoryCache cache, ILogger<ReaderAppFiles> logger) : IReaderAppFiles
{
    public const string TaskName = "Recognizing books for reading apps";

    private const string LookedMarker = "reader-app-files-looked";
    private static readonly TimeSpan LookAgainAfter = TimeSpan.FromMinutes(10);

    public async Task<RecognisedFile?> FindAsync(string document, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (await repository.FindByDocumentAsync(document, access, cancellationToken) is { } found) return found;
        if (cache.TryGetValue(LookedMarker, out _)) return null;

        cache.Set(LookedMarker, true, LookAgainAfter);
        if ((await repository.GetFilesToRecogniseAsync(cancellationToken)).Count > 0)
        {
            tasks.EnqueueTask(TaskName, (ct, services) => services.GetRequiredService<IReaderAppFiles>().RecogniseAllAsync(ct), dedupeKey: LookedMarker);
        }
        return null;
    }

    public async Task RecogniseAsync(Guid fileId, string path, CancellationToken cancellationToken = default)
    {
        try
        {
            await repository.SaveFingerprintAsync(new ReaderAppFile
            {
                MediaPartId = fileId,
                Fingerprint = await FingerprintAsync(path, cancellationToken),
                NameFingerprint = NameFingerprint(path),
                SizeBytes = new FileInfo(path).Length
            }, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not read {FilePath} for reading apps: {Reason}", path, ex.Message);
        }
    }

    public async Task RecogniseAllAsync(CancellationToken cancellationToken = default)
    {
        foreach (var file in await repository.GetFilesToRecogniseAsync(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await RecogniseAsync(file.FileId, file.Path, cancellationToken);
        }
    }

    public static async Task<string> FingerprintAsync(string path, CancellationToken cancellationToken = default)
    {
        const int sampleSize = 1024;
        const int samples = 12;
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, sampleSize, FileOptions.Asynchronous);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        var sample = new byte[sampleSize];
        for (var index = 0; index < samples; index++)
        {
            file.Position = index == 0 ? 0 : (long)sampleSize << (2 * (index - 1));
            var read = await file.ReadAtLeastAsync(sample, sampleSize, throwOnEndOfStream: false, cancellationToken);
            if (read == 0) break;
            hash.AppendData(sample, 0, read);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    public static string NameFingerprint(string path) =>
        Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(path[(path.LastIndexOfAny(['/', '\\']) + 1)..])));
}

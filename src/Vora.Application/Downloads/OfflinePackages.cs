using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Books.Files;

namespace Vora.Application.Downloads;

public sealed record OfflinePackage(string FileName, long SizeBytes);

public sealed record OfflinePackageAnswer(OfflinePackage? Package, string? Problem)
{
    public static readonly OfflinePackageAnswer Working = new(null, null);
    public bool IsWorking => Package == null && Problem == null;
}

public sealed record OfflinePackageOrder(string Folder, string Name, Guid ProfileId, Guid TitleId);

public delegate Task OfflinePackageWriter(IServiceProvider services, ZipArchive package, CancellationToken cancellationToken);

public interface IOfflinePackages
{
    Task<OfflinePackageAnswer> GetAsync(OfflinePackageOrder order, OfflinePackageWriter write, TimeSpan wait, CancellationToken cancellationToken = default);
    string? Find(string folder, string fileName);
}

public sealed class OfflinePackages(IServiceScopeFactory scopes, ILogger<OfflinePackages> logger) : IOfflinePackages
{
    public const string FolderName = "offline";
    public const string CouldNotBeMade = "Vora could not get this ready for saving.";
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(2);

    private const string Extension = ".zip";
    private const string PartialExtension = ".tmp";

    private readonly ConcurrentDictionary<string, Lazy<Task<OfflinePackageAnswer>>> _jobs = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    public async Task<OfflinePackageAnswer> GetAsync(OfflinePackageOrder order, OfflinePackageWriter write, TimeSpan wait, CancellationToken cancellationToken = default)
    {
        if (Made(order) is { } made) return new OfflinePackageAnswer(made, null);

        var job = _jobs.GetOrAdd(order.Name, _ => new Lazy<Task<OfflinePackageAnswer>>(() => Task.Run(() => MakeAsync(order, write), CancellationToken.None))).Value;
        try
        {
            var answer = await job.WaitAsync(wait, cancellationToken);
            _jobs.TryRemove(order.Name, out _);
            return answer;
        }
        catch (TimeoutException)
        {
            return OfflinePackageAnswer.Working;
        }
    }

    public string? Find(string folder, string fileName)
    {
        if (fileName != Path.GetFileName(fileName) || Path.GetExtension(fileName) != Extension) return null;
        var path = Path.Combine(folder, fileName);
        return File.Exists(path) ? path : null;
    }

    private static OfflinePackage? Made(OfflinePackageOrder order)
    {
        if (!Directory.Exists(order.Folder)) return null;
        if (new DirectoryInfo(order.Folder).EnumerateFiles($"{order.Name}.*{Extension}").FirstOrDefault() is not { } file) return null;
        try
        {
            file.LastWriteTimeUtc = DateTime.UtcNow;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return new OfflinePackage(file.Name, file.Length);
    }

    private async Task<OfflinePackageAnswer> MakeAsync(OfflinePackageOrder order, OfflinePackageWriter write)
    {
        await _oneAtATime.WaitAsync();
        var partial = Path.Combine(order.Folder, $"{order.Name}{PartialExtension}");
        try
        {
            Directory.CreateDirectory(order.Folder);
            RemoveOld(order.Folder);
            await using var scope = scopes.CreateAsyncScope();
            await using (var file = File.Create(partial))
            {
                await using var package = new ZipArchive(file, ZipArchiveMode.Create);
                await write(scope.ServiceProvider, package, CancellationToken.None);
            }

            var path = Path.Combine(order.Folder, $"{order.Name}.{await FingerprintAsync(partial)}{Extension}");
            File.Move(partial, path, overwrite: true);
            await scope.ServiceProvider.GetRequiredService<IClientNotifier>().NotifyDownloadReadyAsync(order.ProfileId, OfflineKind.Media, order.TitleId);
            _jobs.TryRemove(order.Name, out _);
            return new OfflinePackageAnswer(new OfflinePackage(Path.GetFileName(path), new FileInfo(path).Length), null);
        }
        catch (BookFileException ex)
        {
            logger.LogWarning("Could not make the saved copy of {TitleId}: {Reason}", order.TitleId, ex.Message);
            return new OfflinePackageAnswer(null, ex.Message);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not make the saved copy of {TitleId}.", order.TitleId);
            return new OfflinePackageAnswer(null, CouldNotBeMade);
        }
        finally
        {
            Delete(partial);
            _oneAtATime.Release();
        }
    }

    private static async Task<string> FingerprintAsync(string path)
    {
        await using var file = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(file))[..16];
    }

    private static void RemoveOld(string folder)
    {
        var before = DateTime.UtcNow - KeptFor;
        foreach (var file in new DirectoryInfo(folder).GetFiles().Where(f => f.LastWriteTimeUtc < before)) Delete(file.FullName);
    }

    private static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

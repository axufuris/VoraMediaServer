using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Application.Media;
using Vora.Application.Metadata.Local;
using Vora.Plugins.Providers.Local;

namespace Vora.Application.Artwork;

public interface ILocalArtworkLocator
{
    Task<string?> ResolveAsync(Guid mediaItemId, string fileName);
    Task<string?> ResolveAsync(string? address);
    Task<LocalArtworkFile> LocateAsync(string? address);
}

public readonly record struct LocalArtworkFile(string? Path, bool FolderOffline)
{
    public static LocalArtworkFile None => new(null, false);
}

public sealed class LocalArtworkLocator(IServiceScopeFactory scopes, ILogger<LocalArtworkLocator> logger) : ILocalArtworkLocator
{
    public async Task<string?> ResolveAsync(Guid mediaItemId, string fileName) =>
        (await LocateAsync(mediaItemId, fileName)).Path;

    public async Task<string?> ResolveAsync(string? address) =>
        (await LocateAsync(address)).Path;

    public Task<LocalArtworkFile> LocateAsync(string? address) =>
        LocalArtworkAddress.TryParse(address, out var mediaItemId, out var fileName)
            ? LocateAsync(mediaItemId, fileName)
            : Task.FromResult(LocalArtworkFile.None);

    private async Task<LocalArtworkFile> LocateAsync(Guid mediaItemId, string fileName)
    {
        using var scope = scopes.CreateScope();
        var source = await scope.ServiceProvider.GetRequiredService<IMediaRepository>().GetLocalMediaSourceAsync(mediaItemId);
        if (source == null) return LocalArtworkFile.None;

        return await Task.Run(() =>
        {
            var folders = new LocalMediaFolders(logger);
            var place = LocalMediaPlace.From(source, folders);
            if (place == null || !place.NamesArtwork(fileName)) return LocalArtworkFile.None;
            if (place.Resolve(fileName, folders) is { } file) return new LocalArtworkFile(file, false);
            return new LocalArtworkFile(null, place.Directories.Count > 0 && place.Directories.All(folders.IsMissing));
        });
    }
}

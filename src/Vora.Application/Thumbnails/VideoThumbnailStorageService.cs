using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vora.Application.Settings;

namespace Vora.Application.Thumbnails;

public class VideoThumbnailStorageService : IVideoThumbnailStorageService
{
    private readonly ILogger<VideoThumbnailStorageService> _logger;

    public string RootDirectory { get; }

    public VideoThumbnailStorageService(IOptions<StoragePathsOptions> storagePaths, ILogger<VideoThumbnailStorageService> logger)
    {
        _logger = logger;
        RootDirectory = StorageRoots.VideoThumbnails(storagePaths.Value);
        try
        {
            Directory.CreateDirectory(RootDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex,
                "The video thumbnails folder {Path} can't be created, so scrub-bar thumbnails won't be generated. Set StoragePaths__VideoThumbnails to a folder the server can write to.",
                RootDirectory);
        }
    }

    public string GetItemDirectory(Guid mediaItemId)
    {
        var id = mediaItemId.ToString("N");
        var shard = id[..2];
        return Path.Combine(RootDirectory, shard, id);
    }

    public string GetSpritePath(Guid mediaItemId) =>
        Path.Combine(GetItemDirectory(mediaItemId), "sprite.webp");

    public string GetVttPath(Guid mediaItemId) =>
        Path.Combine(GetItemDirectory(mediaItemId), "thumbnails.vtt");

    public string GetVersionMarkerPath(Guid mediaItemId) =>
        Path.Combine(GetItemDirectory(mediaItemId), ".version");

    public void EnsureItemDirectory(Guid mediaItemId)
    {
        Directory.CreateDirectory(GetItemDirectory(mediaItemId));
    }

    public void DeleteItemDirectory(Guid mediaItemId)
    {
        try
        {
            var dir = GetItemDirectory(mediaItemId);
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to delete video thumbnail directory for media item {MediaItemId}", mediaItemId);
        }
    }

    public bool HasGeneratedAssets(Guid mediaItemId)
    {
        return File.Exists(GetSpritePath(mediaItemId)) && File.Exists(GetVttPath(mediaItemId));
    }

    public string GetPartDirectory(Guid mediaItemId, Guid sourcePartId) =>
        Path.Combine(GetItemDirectory(mediaItemId), sourcePartId.ToString("N"));

    public string GetPartSpritePath(Guid mediaItemId, Guid sourcePartId) =>
        Path.Combine(GetPartDirectory(mediaItemId, sourcePartId), "sprite.webp");

    public string GetPartVttPath(Guid mediaItemId, Guid sourcePartId) =>
        Path.Combine(GetPartDirectory(mediaItemId, sourcePartId), "thumbnails.vtt");

    public string GetPartSheetPath(Guid mediaItemId, Guid sourcePartId, int sheet) =>
        Path.Combine(GetPartDirectory(mediaItemId, sourcePartId), SheetFileName(sheet));

    public static string SheetFileName(int sheet) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"sheet-{sheet}.webp");

    public bool HasPartSheets(Guid mediaItemId, Guid sourcePartId) =>
        File.Exists(GetPartSheetPath(mediaItemId, sourcePartId, 0));

    public void EnsurePartDirectory(Guid mediaItemId, Guid sourcePartId) =>
        Directory.CreateDirectory(GetPartDirectory(mediaItemId, sourcePartId));

    public bool HasPartAssets(Guid mediaItemId, Guid sourcePartId) =>
        HasPartSheets(mediaItemId, sourcePartId) || File.Exists(GetPartSpritePath(mediaItemId, sourcePartId)) && File.Exists(GetPartVttPath(mediaItemId, sourcePartId));

    public void RemoveSpritesExcept(Guid mediaItemId, IReadOnlyCollection<Guid> sourcePartIds)
    {
        var itemDirectory = GetItemDirectory(mediaItemId);
        if (sourcePartIds.Count == 0 || !Directory.Exists(itemDirectory)) return;

        try
        {
            foreach (var partDirectory in Directory.EnumerateDirectories(itemDirectory))
            {
                if (!Guid.TryParseExact(Path.GetFileName(partDirectory), "N", out var partId) || sourcePartIds.Contains(partId)) continue;
                Directory.Delete(partDirectory, recursive: true);
            }

            foreach (var itemLevelFile in new[] { GetSpritePath(mediaItemId), GetVttPath(mediaItemId), Path.Combine(itemDirectory, "sprite.jpg") })
            {
                if (File.Exists(itemLevelFile)) File.Delete(itemLevelFile);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not remove replaced scrub-bar sprites of media item {MediaItemId}", mediaItemId);
        }
    }
}

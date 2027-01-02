using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vora.Application.Artwork;
using Vora.Application.FileSystem;
using Vora.Application.Settings;
using Vora.Application.Thumbnails;
using Vora.Application.VideoPeople.Requests;

namespace Vora.Application.VideoPeople;

public interface IVideoPersonPhotoStore
{
    Task<string> SaveAsync(Guid personId, byte[] picture, PictureCrop? crop, CancellationToken cancellationToken = default);
    Task<byte[]?> GrabFrameAsync(VideoFrameSource source, double seconds, CancellationToken cancellationToken = default);
    void Remove(string? photoUrl);
}

public sealed class VideoPersonPhotoStore(
    IVideoThumbnailGeneratorService generator,
    IArtworkThumbnailService thumbnails,
    IOptions<StoragePathsOptions> storagePaths,
    ILogger<VideoPersonPhotoStore> logger) : IVideoPersonPhotoStore
{
    public const string UrlPrefix = "/api/artwork/custom/";
    public const string FilePrefix = "person_";
    private static readonly TimeSpan EndMargin = TimeSpan.FromSeconds(0.5);

    private readonly string _folder = StorageRoots.CustomArtwork(storagePaths.Value);

    public async Task<string> SaveAsync(Guid personId, byte[] picture, PictureCrop? crop, CancellationToken cancellationToken = default)
    {
        var photo = VideoPersonPicture.Prepare(picture, crop);
        var fileName = $"{FilePrefix}{personId:N}_{Guid.NewGuid():N}.jpg";
        Directory.CreateDirectory(_folder);
        await File.WriteAllBytesAsync(Path.Combine(_folder, fileName), photo, cancellationToken);
        return UrlPrefix + fileName;
    }

    public async Task<byte[]?> GrabFrameAsync(VideoFrameSource source, double seconds, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(seconds) || !File.Exists(source.FilePath)) return null;

        var latest = source.Duration is { } duration && duration > EndMargin ? duration - EndMargin : TimeSpan.FromDays(1);
        var at = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, latest.TotalSeconds));
        var temp = Path.Combine(Path.GetTempPath(), $"vora-frame-{Guid.NewGuid():N}.jpg");
        try
        {
            return await generator.ExtractFrameAsync(source.FilePath, at, temp, cancellationToken)
                ? await File.ReadAllBytesAsync(temp, cancellationToken)
                : null;
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    public void Remove(string? photoUrl)
    {
        if (PathOf(_folder, photoUrl) is not { } path) return;

        try
        {
            File.Delete(path);
            thumbnails.RemoveThumbnailsForSource(photoUrl);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not remove a replaced photo.");
        }
    }

    public static string? PathOf(string folder, string? photoUrl)
    {
        if (photoUrl is null || !photoUrl.StartsWith(UrlPrefix + FilePrefix, StringComparison.Ordinal)) return null;
        return SafePathResolver.ResolveContainedFilePath(folder, photoUrl[UrlPrefix.Length..]);
    }
}

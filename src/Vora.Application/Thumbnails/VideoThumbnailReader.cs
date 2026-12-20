using System.Text;
using Vora.Application.Media;
using Vora.Application.Settings;

namespace Vora.Application.Thumbnails;

public sealed record ThumbnailFile(byte[]? Bytes, string? Path, DateTime LastModifiedUtc);

public interface IVideoThumbnailReader
{
    Task<ThumbnailFile?> VttAsync(Guid mediaItemId, Guid? partId, bool sheets, CancellationToken cancellationToken = default);
    Task<ThumbnailFile?> ImageAsync(Guid mediaItemId, Guid? partId, int? sheet, CancellationToken cancellationToken = default);
}

public sealed class VideoThumbnailReader(
    IMediaRepository media,
    IVideoThumbnailStorageService storage,
    IVideoThumbnailGeneratorService generator,
    ISystemSettingsRepository settings) : IVideoThumbnailReader
{
    public async Task<ThumbnailFile?> VttAsync(Guid mediaItemId, Guid? partId, bool sheets, CancellationToken cancellationToken = default)
    {
        var source = await media.GetThumbnailSourceAsync(mediaItemId, partId);
        if (source == null) return await StoredTextAsync(storage.GetVttPath(mediaItemId), cancellationToken);

        if (SheetsOf(mediaItemId, source) is not { } layout)
        {
            return await StoredTextAsync(storage.GetPartVttPath(mediaItemId, source.PartId), cancellationToken);
        }

        var vtt = sheets ? layout.SheetsVtt(source.IntervalSeconds) : layout.WholeVtt(source.IntervalSeconds);
        return new ThumbnailFile(Encoding.UTF8.GetBytes(vtt), null, File.GetLastWriteTimeUtc(storage.GetPartSheetPath(mediaItemId, source.PartId, 0)));
    }

    public async Task<ThumbnailFile?> ImageAsync(Guid mediaItemId, Guid? partId, int? sheet, CancellationToken cancellationToken = default)
    {
        var source = await media.GetThumbnailSourceAsync(mediaItemId, partId);
        if (source == null) return sheet is null or 0 ? Stored(storage.GetSpritePath(mediaItemId)) : null;

        if (SheetsOf(mediaItemId, source) is not { } layout)
        {
            return sheet is null or 0 ? Stored(storage.GetPartSpritePath(mediaItemId, source.PartId)) : null;
        }

        if (sheet is { } wanted)
        {
            return wanted >= 0 && wanted < layout.Count ? Stored(storage.GetPartSheetPath(mediaItemId, source.PartId, wanted)) : null;
        }

        if (layout.Count == 1) return Stored(storage.GetPartSheetPath(mediaItemId, source.PartId, 0));
        if (!layout.FitsOneWebp) return null;

        var paths = Enumerable.Range(0, layout.Count).Select(n => storage.GetPartSheetPath(mediaItemId, source.PartId, n)).ToList();
        if (!paths.All(File.Exists)) return null;

        var quality = SpriteSheets.WebpQuality((await settings.GetSettingsAsync()).VideoThumbnailJpegQuality);
        var whole = await generator.StitchSheetsAsync(paths, quality, cancellationToken);
        return whole == null ? null : new ThumbnailFile(whole, null, File.GetLastWriteTimeUtc(paths[0]));
    }

    private SpriteSheets? SheetsOf(Guid mediaItemId, ThumbnailSource source) =>
        source.Tiles > 0 && source.Width > 0 && source.Height > 0 && source.IntervalSeconds > 0 && storage.HasPartSheets(mediaItemId, source.PartId)
            ? SpriteSheets.For(source.Tiles, source.Columns, source.Width, source.Height)
            : null;

    private static ThumbnailFile? Stored(string path) =>
        File.Exists(path) ? new ThumbnailFile(null, path, File.GetLastWriteTimeUtc(path)) : null;

    private static async Task<ThumbnailFile?> StoredTextAsync(string path, CancellationToken cancellationToken) =>
        File.Exists(path) ? new ThumbnailFile(await File.ReadAllBytesAsync(path, cancellationToken), null, File.GetLastWriteTimeUtc(path)) : null;
}

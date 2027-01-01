using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Vora.Application.Books.Files;
using Vora.Domain.Entities.Comics;

namespace Vora.Application.Comics.Text;

public interface IComicTextModels
{
    bool AreReady { get; }
    Task<ComicTextModelFiles> GetAsync(CancellationToken cancellationToken = default);
}

public interface IComicTexts
{
    bool AreOffered { get; }
    Task<IReadOnlyList<ComicTextRegion>> FindAsync(string path, int page, CancellationToken cancellationToken = default);
}

public sealed class ComicTexts(IComicReader reader, IComicLetterReader letters, IComicTextModels models, ComicPageCache cache, ILogger<ComicTexts> logger) : IComicTexts, IDisposable
{
    private const string Note = "text-1";
    private const int PictureWidth = 1600;
    private const double TallestAtOnce = 2.5;
    private readonly SemaphoreSlim _turn = new(1);

    public bool AreOffered => models.AreReady;

    public void Dispose() => _turn.Dispose();

    public async Task<IReadOnlyList<ComicTextRegion>> FindAsync(string path, int page, CancellationToken cancellationToken = default)
    {
        var stamp = ComicFileStamp.Of(path);
        if (Kept(stamp, page) is { } kept) return kept;

        var files = await models.GetAsync(cancellationToken);
        await _turn.WaitAsync(cancellationToken);
        try
        {
            if (Kept(stamp, page) is { } justFound) return justFound;

            var started = Stopwatch.GetTimestamp();
            var regions = await ReadAsync(path, page, files, cancellationToken);
            logger.LogDebug("Read {RegionCount} texts on page {Page} of {FilePath} in {ElapsedMs:0} ms.", regions.Count, page + 1, path, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            cache.AddNote(stamp, page, Note, JsonSerializer.SerializeToUtf8Bytes(regions));
            return regions;
        }
        finally
        {
            _turn.Release();
        }
    }

    private async Task<IReadOnlyList<ComicTextRegion>> ReadAsync(string path, int page, ComicTextModelFiles files, CancellationToken cancellationToken)
    {
        try
        {
            using var picture = await reader.GetPageAsync(path, page, PictureWidth, jpegOnly: true, cancellationToken: cancellationToken);
            if (picture == null) return [];
            using var content = new MemoryStream();
            await picture.Content.CopyToAsync(content, cancellationToken);
            var bytes = content.ToArray();
            var lines = await LinesAsync(bytes, files, cancellationToken);
            return await Task.Run(() => ComicTextLayout.Group(bytes, lines), cancellationToken);
        }
        catch (Exception ex) when (ex is ImageFormatException or BookFileException { Problem: BookFileProblem.Unsupported })
        {
            logger.LogDebug("The text on page {Page} of {FilePath} can't be read: {Reason}", page + 1, path, ex.Message);
            return [];
        }
    }

    private async Task<IReadOnlyList<ComicTextLine>> LinesAsync(byte[] picture, ComicTextModelFiles files, CancellationToken cancellationToken)
    {
        var size = Image.Identify(picture).Size;
        if (size.Height <= size.Width * TallestAtOnce) return await letters.ReadAsync(picture, files, cancellationToken);

        int step = size.Width, around = size.Width / 4;
        var lines = new List<ComicTextLine>();
        using var whole = Image.Load<Rgb24>(picture);
        for (var top = 0; top < size.Height; top += step)
        {
            int bottom = Math.Min(size.Height, top + step), from = Math.Max(0, top - around), to = Math.Min(size.Height, bottom + around);
            using var part = whole.Clone(image => image.Crop(Rectangle.FromLTRB(0, from, size.Width, to)));
            using var jpeg = new MemoryStream();
            await part.SaveAsJpegAsync(jpeg, cancellationToken);
            double scale = (double)(to - from) / size.Height, offset = (double)from / size.Height;
            lines.AddRange((await letters.ReadAsync(jpeg.ToArray(), files, cancellationToken))
                .Select(line => line with { Place = new ComicPanel(line.Place.Left, offset + line.Place.Top * scale, line.Place.Width, line.Place.Height * scale) })
                .Where(line => (line.Place.Top + line.Place.Height / 2) * size.Height is var middle && middle >= top && middle < bottom));
        }
        return lines;
    }

    private List<ComicTextRegion>? Kept(ComicFileStamp stamp, int page)
    {
        using var note = cache.OpenNote(stamp, page, Note);
        if (note == null) return null;
        try
        {
            return JsonSerializer.Deserialize<List<ComicTextRegion>>(note);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

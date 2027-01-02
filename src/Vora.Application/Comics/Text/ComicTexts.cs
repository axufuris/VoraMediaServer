using System.Diagnostics;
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

public sealed record ComicPageText(IReadOnlyList<ComicTextRegion> Regions, bool IsNew);

public sealed record ComicTextProgress(string Fingerprint, int PagesRead, int Pages);

public interface IComicTexts
{
    bool AreOffered { get; }
    Task<ComicPageText> FindAsync(string path, int page, CancellationToken cancellationToken = default);
    Task ReadAheadAsync(string path, int page, IComicReader pictures, CancellationToken cancellationToken = default);
    Task<ComicTextProgress> GetProgressAsync(string path, IReadOnlyList<ComicPage> pages, CancellationToken cancellationToken = default);
}

public sealed class ComicTexts(IComicReader reader, IComicLetterReader letters, IComicTextModels models, IComicTextStore store, ILogger<ComicTexts> logger) : IComicTexts, IDisposable
{
    private const int PictureWidth = 1600;
    private const double TallestAtOnce = 2.5;
    private const int LockCount = 32;
    private readonly SemaphoreSlim _turn = new(1);
    private readonly SemaphoreSlim[] _pages = Enumerable.Range(0, LockCount).Select(_ => new SemaphoreSlim(1)).ToArray();

    public bool AreOffered => models.AreReady;

    public static IReadOnlyList<int> PagesWithText(IReadOnlyList<ComicPage> pages)
    {
        var credits = ComicCreditsPage.IndexIn(pages);
        return pages.Where(page => page.IsReadable && page.Index != credits).Select(page => page.Index).ToList();
    }

    public void Dispose()
    {
        _turn.Dispose();
        foreach (var page in _pages) page.Dispose();
    }

    public async Task<ComicPageText> FindAsync(string path, int page, CancellationToken cancellationToken = default)
    {
        if (await KeptAsync(path, page, cancellationToken) is { } kept) return new ComicPageText(kept, false);

        return await OneAtATimeAsync(path, page, async () =>
        {
            if (await KeptAsync(path, page, cancellationToken) is { } justFound) return new ComicPageText(justFound, false);

            var regions = await ReadAsync(path, page, reader, gently: false, cancellationToken);
            try
            {
                store.Keep(path, page, regions);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Could not keep the text on page {Page} of {FilePath}.", page + 1, path);
                return new ComicPageText(regions, false);
            }
            return new ComicPageText(regions, true);
        }, cancellationToken);
    }

    public async Task ReadAheadAsync(string path, int page, IComicReader pictures, CancellationToken cancellationToken = default)
    {
        await OneAtATimeAsync(path, page, async () =>
        {
            if (await KeptAsync(path, page, cancellationToken) is not null) return true;

            var regions = await ReadAsync(path, page, pictures, gently: true, cancellationToken);
            try
            {
                store.Keep(path, page, regions);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new ComicTextNotKeptException(ex);
            }
            return true;
        }, cancellationToken);
    }

    public Task<ComicTextProgress> GetProgressAsync(string path, IReadOnlyList<ComicPage> pages, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            var wanted = PagesWithText(pages);
            var read = store.PagesRead(path);
            return new ComicTextProgress(store.FingerprintOf(path), wanted.Count(read.Contains), wanted.Count);
        }, cancellationToken);

    private Task<IReadOnlyList<ComicTextRegion>?> KeptAsync(string path, int page, CancellationToken cancellationToken) =>
        Task.Run(() => store.Find(path, page), cancellationToken);

    private async Task<T> OneAtATimeAsync<T>(string path, int page, Func<Task<T>> read, CancellationToken cancellationToken)
    {
        var gate = _pages[(uint)HashCode.Combine(path, page) % LockCount];
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await read();
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<IReadOnlyList<ComicTextRegion>> ReadAsync(string path, int page, IComicReader pictures, bool gently, CancellationToken cancellationToken)
    {
        var files = await models.GetAsync(cancellationToken);
        var started = Stopwatch.GetTimestamp();
        try
        {
            using var picture = await pictures.GetPageAsync(path, page, PictureWidth, jpegOnly: true, cancellationToken: cancellationToken);
            if (picture == null) return [];
            using var content = new MemoryStream();
            await picture.Content.CopyToAsync(content, cancellationToken);
            var bytes = content.ToArray();
            var lines = await LinesAsync(bytes, files, gently, cancellationToken);
            var regions = await Task.Run(() => ComicTextLayout.Group(bytes, lines), cancellationToken);
            logger.LogDebug("Read {RegionCount} texts on page {Page} of {FilePath} in {ElapsedMs:0} ms.", regions.Count, page + 1, path, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            return regions;
        }
        catch (Exception ex) when (ex is ImageFormatException or BookFileException { Problem: BookFileProblem.Unsupported })
        {
            logger.LogDebug("The text on page {Page} of {FilePath} can't be read: {Reason}", page + 1, path, ex.Message);
            return [];
        }
    }

    private async Task<IReadOnlyList<ComicTextLine>> InTurnAsync(byte[] picture, ComicTextModelFiles files, bool gently, CancellationToken cancellationToken)
    {
        await _turn.WaitAsync(cancellationToken);
        try
        {
            return await letters.ReadAsync(picture, files, gently, cancellationToken);
        }
        finally
        {
            _turn.Release();
        }
    }

    private async Task<IReadOnlyList<ComicTextLine>> LinesAsync(byte[] picture, ComicTextModelFiles files, bool gently, CancellationToken cancellationToken)
    {
        var size = Image.Identify(picture).Size;
        if (size.Height <= size.Width * TallestAtOnce) return await InTurnAsync(picture, files, gently, cancellationToken);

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
            lines.AddRange((await InTurnAsync(jpeg.ToArray(), files, gently, cancellationToken))
                .Select(line => line with { Place = new ComicPanel(line.Place.Left, offset + line.Place.Top * scale, line.Place.Width, line.Place.Height * scale) })
                .Where(line => (line.Place.Top + line.Place.Height / 2) * size.Height is var middle && middle >= top && middle < bottom));
        }
        return lines;
    }
}

public sealed class ComicTextNotKeptException(Exception inner) : Exception("The text Vora read in a comic could not be saved in its data folder.", inner);

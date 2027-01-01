using System.Collections.Concurrent;
using SixLabors.ImageSharp;
using Vora.Application.Books.Files;
using Vora.Application.Comics.Archives;
using Vora.Application.Comics.Pdf;

namespace Vora.Application.Comics;

public sealed class ComicReader(ComicPageCache cache, IPdfPages pdf, IAvifDecoder avif, ComicLimits? limits = null) : IComicReader
{
    private const int RememberedComics = 64;
    private const int LockCount = 64;
    private const int MeasuredAtOnce = 4;
    private const int FullSize = int.MaxValue;
    private const double PdfPointsPerInch = 72;
    private const double PdfDotsPerInch = 200;

    private readonly ComicLimits _limits = limits ?? ComicLimits.Default;
    private readonly ConcurrentDictionary<string, Layout> _layouts = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim[] _extractions = Locks();
    private readonly SemaphoreSlim[] _pages = Locks();
    private readonly SemaphoreSlim _resizes = new(Math.Clamp(Environment.ProcessorCount / 2, 1, 4));

    public async Task<ComicBook> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        var layout = await LayoutOfAsync(path, cancellationToken);
        return new ComicBook(layout.Format, layout.PageCount, layout.CoverIndex, layout.Info) { PageNames = layout.PageNames };
    }

    public async Task<IReadOnlyList<ComicPage>> GetPagesAsync(string path, CancellationToken cancellationToken = default)
    {
        var layout = await LayoutOfAsync(path, cancellationToken);
        var sizes = layout.PdfSizes ?? await MeasureAsync(layout, cancellationToken);
        var mostAreWide = sizes.Count(size => size.Width > size.Height) * 2 > sizes.Count;
        var markedDouble = layout.Info?.Pages.Where(page => page.IsDoublePage).Select(page => page.Image).ToHashSet() ?? [];
        return sizes
            .Select((size, i) => new ComicPage(i, layout.PageNames[i], size.Width, size.Height, markedDouble.Contains(i) || (!mostAreWide && size.Width > size.Height)))
            .ToList();
    }

    public async Task<ComicPageImage> GetCoverAsync(string path, int? width = null, bool jpegOnly = false, CancellationToken cancellationToken = default)
    {
        var layout = await LayoutOfAsync(path, cancellationToken);
        return (await GetPageAsync(path, layout.CoverIndex, width, jpegOnly, cancellationToken))!;
    }

    public async Task<ComicPageImage?> GetPageAsync(string path, int index, int? width = null, bool jpegOnly = false, CancellationToken cancellationToken = default)
    {
        if (width is <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        var layout = await LayoutOfAsync(path, cancellationToken);
        if (index < 0 || index >= layout.PageCount) return null;

        int? step = width is { } wanted ? ComicPageWidths.StepFor(wanted) : null;
        if (layout.PdfSizes is { } sizes) step ??= Math.Max(1, sizes[index].Width);
        else if (jpegOnly) step ??= FullSize;
        if (FromCache(layout.Stamp, index, step) is { } kept) return kept;

        var pageLock = _pages[LockFor($"{layout.Stamp.Path}|{index}|{step}")];
        await pageLock.WaitAsync(cancellationToken);
        try
        {
            if (FromCache(layout.Stamp, index, step) is { } justMade) return justMade;
            if (layout.PdfSizes != null)
            {
                var drawn = await pdf.DrawAsync(path, index, step!.Value, cancellationToken);
                cache.Add(layout.Stamp, index, step, drawn);
                return new ComicPageImage(new MemoryStream(drawn, writable: false), ComicPicture.Jpeg);
            }
            var original = await ReadOriginalAsync(layout, index, cancellationToken);
            return await PrepareAsync(layout, index, step, jpegOnly, original, cancellationToken);
        }
        finally
        {
            pageLock.Release();
        }
    }

    private async Task<ComicPageImage> PrepareAsync(Layout layout, int index, int? step, bool jpegOnly, byte[] original, CancellationToken cancellationToken)
    {
        var mediaType = ComicPicture.MediaTypeOf(original) ?? throw new BookFileException(BookFileProblem.Unsupported, "The page isn't a picture Vora reads.");
        if (step == null && ComicPicture.BrowsersShow(mediaType)) return Unchanged();

        var details = mediaType == ComicPicture.Avif ? AvifDetails.Read(original) : null;
        if (!ComicPicture.CanDecode(mediaType) && details is not { IsWhole: true })
        {
            return jpegOnly ? throw new BookFileException(BookFileProblem.Unsupported, $"Vora can't turn this {mediaType} page into a JPEG.") : Unchanged();
        }

        var size = ComicPicture.SizeOf(original) ?? throw new BookFileException(BookFileProblem.Damaged, "The page's picture is damaged.");
        if ((long)size.Width * size.Height > _limits.MaxImagePixels)
        {
            throw new BookFileException(BookFileProblem.TooLarge, $"The page is {size.Width} x {size.Height}, more than Vora allows.");
        }
        if (step >= size.Width && details == null && (jpegOnly ? mediaType == ComicPicture.Jpeg : ComicPicture.BrowsersShow(mediaType))) return Unchanged();

        await _resizes.WaitAsync(cancellationToken);
        try
        {
            var drawable = details == null ? original : await DecodeAvifAsync(original, details, cancellationToken);
            var resized = await Task.Run(() => ComicPicture.ResizeToJpeg(drawable, step ?? size.Width, details), cancellationToken);
            cache.Add(layout.Stamp, index, step, resized);
            return new ComicPageImage(new MemoryStream(resized, writable: false), ComicPicture.Jpeg);
        }
        catch (BookFileException) when (details != null && !jpegOnly)
        {
            return Unchanged();
        }
        catch (Exception ex) when (ex is ImageFormatException or NotSupportedException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
        {
            throw new BookFileException(BookFileProblem.Damaged, "The page's picture is damaged.", ex);
        }
        finally
        {
            _resizes.Release();
        }

        ComicPageImage Unchanged() => new(new MemoryStream(original, writable: false), mediaType);
    }

    private async Task<byte[]> DecodeAvifAsync(byte[] original, AvifDetails details, CancellationToken cancellationToken)
    {
        var decoded = await avif.ToPngAsync(original, _limits.MaxImagePixels, cancellationToken);
        return ComicPicture.SizeOf(decoded) == (details.StoredWidth, details.StoredHeight)
            ? decoded
            : throw new BookFileException(BookFileProblem.Unsupported, "The page's AVIF picture can't be drawn whole.");
    }

    private async Task<byte[]> ReadOriginalAsync(Layout layout, int index, CancellationToken cancellationToken)
    {
        if (!layout.MustReadInOrder)
        {
            return await Task.Run(() =>
            {
                using var archive = ComicArchive.Open(layout.Stamp.Path, layout.Format, _limits);
                return archive.Read(layout.Entries[index], cancellationToken);
            }, cancellationToken);
        }

        byte[]? wanted = null;
        await UnpackAsync(layout, index, (page, content) =>
        {
            if (page == index) wanted = content;
        }, cancellationToken);
        return wanted ?? throw new BookFileException(BookFileProblem.Damaged, "The page is missing from the archive.");
    }

    private async Task<IReadOnlyList<(int Width, int Height)>> MeasureAsync(Layout layout, CancellationToken cancellationToken)
    {
        if (layout.Sizes is { } known) return known;

        var sizes = new (int Width, int Height)[layout.PageCount];
        void Measure(int page, byte[] content) => sizes[page] = ComicPicture.SizeOf(content) ?? default;

        if (layout.MustReadInOrder)
        {
            await UnpackAsync(layout, null, Measure, cancellationToken);
        }
        else
        {
            await Task.WhenAll(Enumerable.Range(0, Math.Min(MeasuredAtOnce, layout.Entries.Count)).Select(first => Task.Run(() =>
            {
                using var archive = ComicArchive.Open(layout.Stamp.Path, layout.Format, _limits, inSmallPieces: true);
                for (var i = first; i < layout.Entries.Count; i += MeasuredAtOnce) sizes[i] = SizeOf(archive, layout.Entries[i], cancellationToken);
            }, cancellationToken)));
        }
        layout.Sizes = sizes;
        return sizes;
    }

    private static (int Width, int Height) SizeOf(ComicArchive archive, ComicEntry entry, CancellationToken cancellationToken)
    {
        foreach (var length in ComicPicture.HeadLengths)
        {
            if (entry.Length > length && ComicPicture.SizeOf(archive.ReadHead(entry, length, cancellationToken)) is { } early) return early;
        }
        return ComicPicture.SizeOf(archive.Read(entry, cancellationToken)) ?? default;
    }

    private async Task UnpackAsync(Layout layout, int? only, Action<int, byte[]> onPage, CancellationToken cancellationToken)
    {
        var extraction = _extractions[LockFor(layout.Stamp.Path)];
        await extraction.WaitAsync(cancellationToken);
        try
        {
            if (ReadKept(layout, only, onPage)) return;

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(_limits.ExtractionTimeLimit);
            using var filling = cache.KeepWhileFilling(layout.Stamp);
            await Task.Run(() =>
            {
                var pages = layout.Entries.Select((entry, i) => (entry.Name, Index: i)).ToDictionary(page => page.Name, page => page.Index, StringComparer.Ordinal);
                using var archive = ComicArchive.Open(layout.Stamp.Path, layout.Format, _limits);
                archive.ReadInOrder(entry => pages.ContainsKey(entry.Name), (entry, content) =>
                {
                    var page = pages[entry.Name];
                    cache.Add(layout.Stamp, page, null, content);
                    onPage(page, content);
                }, limit.Token);
            }, limit.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new BookFileException(BookFileProblem.TooLarge, "The archive took longer to unpack than Vora allows.");
        }
        finally
        {
            extraction.Release();
        }
    }

    private bool ReadKept(Layout layout, int? only, Action<int, byte[]> onPage)
    {
        var wanted = only is { } one ? [one] : Enumerable.Range(0, layout.PageCount).ToList();
        if (!wanted.All(page => cache.Contains(layout.Stamp, page, null))) return false;
        foreach (var page in wanted)
        {
            using var file = cache.Open(layout.Stamp, page, null);
            if (file == null) return false;
            var content = new byte[file.Length];
            file.ReadExactly(content);
            onPage(page, content);
        }
        return true;
    }

    private ComicPageImage? FromCache(ComicFileStamp stamp, int index, int? step)
    {
        var file = cache.Open(stamp, index, step);
        if (file == null) return null;
        var head = new byte[16];
        var read = file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        file.Position = 0;
        if (ComicPicture.MediaTypeOf(head.AsSpan(0, read)) is { } mediaType && ComicPicture.BrowsersShow(mediaType)) return new ComicPageImage(file, mediaType);
        file.Dispose();
        return null;
    }

    private async Task<Layout> LayoutOfAsync(string path, CancellationToken cancellationToken)
    {
        var stamp = ComicFileStamp.Of(path);
        if (_layouts.TryGetValue(path, out var known) && known.Stamp == stamp) return known;

        var check = BookFileSniffer.Check(path);
        if (!check.IsBook) throw new BookFileException(BookFileProblem.NotABook, check.Reason ?? "The file isn't a comic.");
        var layout = check.Format == BookFileFormat.Pdf
            ? await ReadPdfAsync(stamp, cancellationToken)
            : await Task.Run(() => ReadArchive(stamp, check.Format, cancellationToken), cancellationToken);

        if (_layouts.Count >= RememberedComics) _layouts.Clear();
        _layouts[path] = layout;
        return layout;
    }

    private async Task<Layout> ReadPdfAsync(ComicFileStamp stamp, CancellationToken cancellationToken)
    {
        var points = await pdf.GetSizesAsync(stamp.Path, cancellationToken);
        var sizes = points.Select(page => PdfSize(page.Width, page.Height)).ToList();
        return new Layout(stamp, BookFileFormat.Pdf, [], sizes.Select((_, i) => $"{i + 1}").ToList(), null, 0, false) { PdfSizes = sizes };
    }

    private static (int Width, int Height) PdfSize(double width, double height)
    {
        if (!(width > 0 && height > 0)) return default;
        var drawn = Math.Clamp((int)Math.Round(width / PdfPointsPerInch * PdfDotsPerInch), 1, ComicPageWidths.Steps[^1]);
        return PdfPageHost.Fit(width, height, drawn);
    }

    private Layout ReadArchive(ComicFileStamp stamp, BookFileFormat format, CancellationToken cancellationToken)
    {
        using var archive = ComicArchive.Open(stamp.Path, format, _limits, inSmallPieces: true);
        var entries = ComicArchive.PagesIn(archive.Entries, _limits);
        if (entries.Count == 0) throw new BookFileException(BookFileProblem.NotABook, "The archive holds no pictures.");

        var info = ReadInfo(archive, stamp.Path, format, cancellationToken);
        var cover = info?.Pages.FirstOrDefault(page => page.Type == "FrontCover" && page.Image < entries.Count)?.Image ?? 0;
        return new Layout(stamp, format, entries, entries.Select(entry => entry.Name).ToList(), info, cover, archive.MustReadInOrder);
    }

    private ComicInfo? ReadInfo(ComicArchive archive, string path, BookFileFormat format, CancellationToken cancellationToken)
    {
        var entry = archive.Entries
            .Where(item => item.Name.Split('/')[^1].Equals(ComicInfo.FileName, StringComparison.OrdinalIgnoreCase) && item.Length <= _limits.MaxInfoBytes)
            .MinBy(item => item.Name.Count(c => c == '/'));
        if (entry == null) return null;
        try
        {
            byte[]? content = null;
            if (archive.MustReadInOrder)
            {
                using var inOrder = ComicArchive.Open(path, format, _limits);
                inOrder.ReadInOrder(item => item == entry, (_, read) => content = read, cancellationToken);
            }
            else content = archive.Read(entry, cancellationToken);
            return content == null ? null : ComicInfo.Read(content, _limits);
        }
        catch (BookFileException)
        {
            return null;
        }
    }

    private static int LockFor(string key) => (int)((uint)string.GetHashCode(key, StringComparison.Ordinal) % LockCount);

    private static SemaphoreSlim[] Locks() => Enumerable.Range(0, LockCount).Select(_ => new SemaphoreSlim(1)).ToArray();

    private sealed record Layout(
        ComicFileStamp Stamp,
        BookFileFormat Format,
        IReadOnlyList<ComicEntry> Entries,
        IReadOnlyList<string> PageNames,
        ComicInfo? Info,
        int CoverIndex,
        bool MustReadInOrder)
    {
        public int PageCount => PageNames.Count;
        public IReadOnlyList<(int Width, int Height)>? PdfSizes { get; init; }
        public IReadOnlyList<(int Width, int Height)>? Sizes { get; set; }
    }
}

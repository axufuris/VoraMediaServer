using System.Text;
using System.Xml.Linq;
using Vora.Application.Books.Files;
using Vora.Application.Books.Files.Epub;
using Vora.Application.Books.ReadAlong;

namespace Vora.Application.Books.Reading;

public sealed class Ebook
{
    private readonly string _path;
    private readonly EbookAddresses _addresses;
    private readonly Dictionary<string, EpubResource> _resources;
    private readonly IReadOnlyList<NarrationClip> _clips;
    private readonly IReadOnlyList<string> _order;

    private Ebook(string path, EpubFile epub, BookArchive archive)
    {
        _path = path;
        var book = epub.Book;
        _resources = book.Resources.DistinctBy(resource => resource.Path).ToDictionary(resource => resource.Path, StringComparer.Ordinal);
        _addresses = new EbookAddresses(book.Resources);

        var readable = book.Spine.Where(item => EbookKinds.Of(item.Resource.MediaType) is EbookKind.Page or EbookKind.Drawing).DistinctBy(item => item.Resource.Path).ToList();
        var order = readable.Where(item => item.IsLinear).ToList();
        if (order.Count == 0) order = readable;
        if (order.Count == 0) throw new BookFileException(BookFileProblem.Damaged, "The book has no pages Vora can show.");

        Manifest = EbookManifestBuilder.Build(book, order, _resources, _addresses);
        Positions = EbookManifestBuilder.Positions(book, order, archive);
        _order = order.Select(item => item.Resource.Path).ToList();
        var read = _order.ToHashSet(StringComparer.Ordinal);
        _clips = NarrationReader.Read(epub, order.Select(item => item.Resource), _addresses)
            .Where(clip => read.Contains(clip.Page) && EbookKinds.Of(_resources[clip.Audio].MediaType) == EbookKind.Sound)
            .ToList();
        NarrationAudio = _clips.Select(clip => clip.Audio).Distinct(StringComparer.Ordinal).ToList();
    }

    public EbookManifest Manifest { get; }

    public EbookPositions Positions { get; }

    public IReadOnlyList<string> NarrationAudio { get; }

    public static Ebook Open(string epubPath)
    {
        using var epub = EpubFile.Open(epubPath);
        if (epub.Protection != BookProtection.None)
        {
            throw new BookFileException(BookFileProblem.Protected, "The book is protected, so it can't be read in Vora.");
        }
        using var archive = BookArchive.Open(epubPath);
        return new Ebook(epubPath, epub, archive);
    }

    public EbookContent? Read(string pathInBook, CancellationToken cancellationToken = default)
    {
        if (!_resources.TryGetValue(pathInBook, out var resource)) return null;
        var kind = EbookKinds.Of(resource.MediaType);
        if (kind == EbookKind.Other) return null;

        var content = ReadBytes(resource.Path, kind);
        cancellationToken.ThrowIfCancellationRequested();
        switch (kind)
        {
            case EbookKind.Page:
                return new EbookContent(PageCleaner.CleanPage(content, resource.Path, _addresses, cancellationToken), EbookKinds.PageType);
            case EbookKind.Drawing:
                return new EbookContent(PageCleaner.CleanDrawing(content, resource.Path, _addresses), EbookKinds.DrawingType);
            case EbookKind.Style:
                return new EbookContent(Encoding.UTF8.GetBytes(PageCleaner.CleanStyle(BookXml.Decode(content), resource.Path, _addresses)), "text/css");
            case EbookKind.Picture:
                return BookImage.KindOf(content) is { } picture ? new EbookContent(content, picture.MediaType) : null;
            case EbookKind.Font:
                return EbookKinds.FontType(content) is { } font ? new EbookContent(content, font) : null;
            default:
                return new EbookContent(content, resource.MediaType);
        }
    }

    public EbookContent? ReadWithSentences(string pathInBook, CancellationToken cancellationToken = default) =>
        MarkedPage(pathInBook, cancellationToken) is { } page
            ? new EbookContent(PageCleaner.Write(page.Document), EbookKinds.PageType)
            : Read(pathInBook, cancellationToken);

    internal IReadOnlyList<BookPageSentences> Sentences(CancellationToken cancellationToken = default)
    {
        var pages = new List<BookPageSentences>();
        foreach (var path in _order)
        {
            if (MarkedPage(path, cancellationToken) is { Sentences.Count: > 0 } page) pages.Add(new BookPageSentences(EbookAddresses.Href(path), page.Sentences));
        }
        return pages;
    }

    private (XDocument Document, IReadOnlyList<PageSentence> Sentences)? MarkedPage(string path, CancellationToken cancellationToken)
    {
        if (!_resources.TryGetValue(path, out var resource) || EbookKinds.Of(resource.MediaType) != EbookKind.Page) return null;
        var page = PageCleaner.CleanPageTree(ReadBytes(path, EbookKind.Page), path, _addresses, cancellationToken);
        return page.Root is { } root ? (page, SentenceMarker.Mark(root, cancellationToken)) : null;
    }

    public Stream OpenNarrationAudio(string pathInBook)
    {
        if (!NarrationAudio.Contains(pathInBook)) throw new ArgumentException("The file isn't part of the book's narration.", nameof(pathInBook));
        var archive = BookArchive.Open(_path);
        try
        {
            return new ArchiveEntryStream(archive, archive.OpenRead(pathInBook));
        }
        catch
        {
            archive.Dispose();
            throw;
        }
    }

    public IReadOnlyList<EbookNarrationPart>? Narration(IReadOnlyDictionary<string, double> audioLengths)
    {
        if (_clips.Count == 0) return null;
        var starts = new Dictionary<string, double>(StringComparer.Ordinal);
        double total = 0;
        foreach (var audio in NarrationAudio)
        {
            if (!audioLengths.TryGetValue(audio, out var length)) throw new ArgumentException($"The length of {audio} is missing.", nameof(audioLengths));
            starts[audio] = total;
            total += length;
        }

        var items = _clips.Select(clip =>
        {
            var start = starts[clip.Audio];
            var length = audioLengths[clip.Audio];
            return (Clip: clip, Begin: start + Math.Min(clip.Begin, length), End: start + Math.Min(clip.End ?? length, length));
        });
        return items.Where(item => item.End > item.Begin)
            .GroupBy(item => (item.Clip.Page, item.Clip.Audio))
            .Select(part => new EbookNarrationPart(
                EbookAddresses.Href(part.Key.Page),
                EbookAddresses.Href(part.Key.Audio),
                part.Select(item => new EbookNarrationItem(item.Clip.Fragment, Math.Round(item.Begin, 3), Math.Round(item.End, 3))).ToList()))
            .ToList();
    }

    private byte[] ReadBytes(string path, EbookKind kind)
    {
        using var archive = BookArchive.Open(_path);
        var content = archive.ReadBytes(path, kind == EbookKind.Style ? EbookLimits.LongestStyle : EbookLimits.LongestResource);
        if (kind != EbookKind.Font) return content;

        using var epub = EpubFile.Open(_path);
        return epub.ReadResource(path);
    }
}

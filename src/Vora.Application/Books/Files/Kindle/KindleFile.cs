using System.Globalization;
using Vora.Application.Books.Files.Epub;

namespace Vora.Application.Books.Files.Kindle;

public sealed class KindleFile : IDisposable
{
    private const int CoverField = 201;
    private const int ThumbnailField = 202;
    private const int Kf8BoundaryField = 121;
    private const int CoverAddressField = 129;
    private const string CoverAddressPrefix = "kindle:embed:";

    private readonly Stream _stream;
    private readonly PalmDatabase _database;
    private readonly KindleHeader _first;
    private readonly KindleHeader _header;

    private KindleFile(Stream stream, PalmDatabase database, KindleHeader first, KindleHeader header)
    {
        _stream = stream;
        _database = database;
        _first = first;
        _header = header;
        IsPrintReplica = database.Count > 1 && database.LengthOf(1) is > 4 and < 1_000_000 && database.Read(1).AsSpan().StartsWith("%MOP"u8);
        Protection = first.IsEncrypted || header.IsEncrypted ? BookProtection.Kindle : BookProtection.None;
        Metadata = KindleMetadata.Read(header, first);
    }

    public BookFileFormat Format =>
        IsPrintReplica ? BookFileFormat.KindlePrintReplica
        : _header.IsKf8 ? BookFileFormat.Azw3
        : BookFileFormat.Mobi;

    public BookProtection Protection { get; }

    public BookMetadata Metadata { get; }

    public bool CanConvert => Protection == BookProtection.None && !IsPrintReplica;

    private bool IsPrintReplica { get; }

    public static KindleFile Open(string path) =>
        Open(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

    public static KindleFile Open(Stream stream)
    {
        try
        {
            return Guarded(() =>
            {
                var database = new PalmDatabase(stream);
                var first = new KindleHeader(database, 0);
                return new KindleFile(stream, database, first, FindKf8(database, first) ?? first);
            });
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    public BookImage? ReadCover()
    {
        if (Protection != BookProtection.None) return null;
        try
        {
            return Guarded(() =>
            {
                var start = _first.FirstResource;
                var offsets = new[] { _header.Number(CoverField), CoverAddress(), _header.Number(ThumbnailField) };
                foreach (var offset in offsets.OfType<uint>().Where(offset => offset < _database.Count))
                {
                    var content = _database.LengthOf(start + (int)offset) > 0 ? _database.Read(start + (int)offset) : [];
                    if (BookImage.KindOf(content) is not null) return BookImage.Read(content);
                }
                return null;
            });
        }
        catch (BookFileException)
        {
            return null;
        }
    }

    public void ConvertToEpub(Stream output, CancellationToken cancellationToken = default)
    {
        if (Protection != BookProtection.None)
        {
            throw new BookFileException(BookFileProblem.Protected, "The Kindle book is protected, so it can't be converted.");
        }
        if (IsPrintReplica)
        {
            throw new BookFileException(BookFileProblem.Unsupported, "The file is a Kindle Print Replica, which holds fixed pages instead of text.");
        }

        Guarded(() =>
        {
            Convert(output, cancellationToken);
            return true;
        });
    }

    public void Dispose() => _stream.Dispose();

    private void Convert(Stream output, CancellationToken cancellationToken)
    {
        var resources = new KindleResources(_database, ResourceRanges());
        var title = Metadata.Title ?? "Untitled";
        var viewport = Viewport();
        var draft = _header.IsKf8
            ? Kf8Book.Read(_database, _header, resources, title, viewport, cancellationToken)
            : MobiBook.Read(_database, _header, resources, title, cancellationToken);
        if (!draft.Documents.Any(HasContent))
        {
            throw new BookFileException(BookFileProblem.Damaged, "The Kindle book has no readable text.");
        }

        var coverNumber = (_header.Number(CoverField) ?? CoverAddress()) is { } offset && offset < _database.Count ? (int)offset + 1 : 0;
        var cover = resources.Find(coverNumber) is { } picture && picture.MediaType.StartsWith("image/", StringComparison.Ordinal)
            ? resources.Use(coverNumber)
            : null;
        EpubWriter.Write(
            new EpubDraft
            {
                Metadata = Metadata,
                Documents = draft.Documents,
                Files =
                [
                    .. draft.Files,
                    .. resources.Used.OrderBy(resource => resource.Path, StringComparer.Ordinal)
                        .Select(resource => new EpubDraftFile(resource.Path, resource.MediaType, () => resources.Read(resource)))
                ],
                Contents = draft.Contents,
                Landmarks = draft.Landmarks,
                PageProgression = Progression(),
                FixedLayout = viewport,
                CoverPath = cover?.Path
            },
            output,
            cancellationToken);
    }

    private static bool HasContent(EpubDraftDocument document) =>
        document.Content.DescendantsNamed("body").Any(body => body.Text() is not null || body.DescendantsNamed("img").Any() || body.DescendantsNamed("svg").Any());

    private IEnumerable<(int Start, int End)> ResourceRanges() =>
        _header == _first
            ? [(_first.FirstResource, _database.Count)]
            : [(_first.FirstResource, _header.Start - 1), (_header.FirstResource, _database.Count)];

    private uint? CoverAddress() =>
        _header.Text(CoverAddressField) is { } address && address.StartsWith(CoverAddressPrefix, StringComparison.OrdinalIgnoreCase)
            && Kf8Book.FromBase32(new string(address[CoverAddressPrefix.Length..].TakeWhile(char.IsAsciiLetterOrDigit).ToArray())) is > 0 and var number
                ? (uint)number - 1
                : null;

    private (int Width, int Height)? Viewport()
    {
        if (!string.Equals(_header.Text(122), "true", StringComparison.OrdinalIgnoreCase)) return null;
        var size = _header.Text(126)?.Split('x', 'X') ?? [];
        return size.Length == 2
            && int.TryParse(size[0], NumberStyles.None, CultureInfo.InvariantCulture, out var width)
            && int.TryParse(size[1], NumberStyles.None, CultureInfo.InvariantCulture, out var height)
            && width > 0 && height > 0
                ? (width, height)
                : null;
    }

    private EpubPageProgression Progression() => (_header.Text(527) ?? _header.Text(525))?.ToLowerInvariant() switch
    {
        "rtl" or "horizontal-rl" or "vertical-rl" => EpubPageProgression.RightToLeft,
        "ltr" or "horizontal-lr" => EpubPageProgression.LeftToRight,
        _ => EpubPageProgression.Default
    };

    private static KindleHeader? FindKf8(PalmDatabase database, KindleHeader first)
    {
        if (first.IsKf8) return null;
        if (first.Number(Kf8BoundaryField) is { } start && start < database.Count && IsBoundary(database, (int)start - 1))
        {
            return new KindleHeader(database, (int)start);
        }
        for (var record = first.TextRecordCount; record < database.Count - 1; record++)
        {
            if (IsBoundary(database, record)) return new KindleHeader(database, record + 1);
        }
        return null;
    }

    private static bool IsBoundary(PalmDatabase database, int record) =>
        database.LengthOf(record) == 8 && database.Read(record).AsSpan().SequenceEqual("BOUNDARY"u8);

    private static T Guarded<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException or ArgumentException)
        {
            throw new BookFileException(BookFileProblem.Damaged, "The Kindle book is damaged.", ex);
        }
    }
}

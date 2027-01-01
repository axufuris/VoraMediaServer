using Vora.Application.Books.Files;
using Vora.Application.Books.Files.Epub;
using Vora.Application.Books.Files.Kindle;
using Vora.Application.Comics.Pdf;
using Vora.Plugins;

namespace Vora.Application.Books.Scanning;

public sealed record EbookFile(string Root, string Path, bool SharesFolder);

public sealed record EbookReading(EbookScanRecord? Record, string? WhyNot);

public interface IEbookReader
{
    Task<EbookReading> ReadAsync(Guid libraryId, EbookFile file, string? customPattern, CancellationToken cancellationToken = default);
    IReadOnlyList<string> ReadGenres(EbookFile file);
}

public sealed class EbookReader(IBookCoverStore covers, IPdfPages pdf) : IEbookReader
{
    public const string CalibreDetailsName = "metadata.opf";

    private const int CoverWidth = 1200;
    private const long LargestDetailsBytes = 4 * 1024 * 1024;

    private sealed record Contents(BookMetadata Details, BookImage? Cover, bool IsProtected);

    public async Task<EbookReading> ReadAsync(Guid libraryId, EbookFile file, string? customPattern, CancellationToken cancellationToken = default)
    {
        var check = BookFileSniffer.Check(file.Path);
        if (!check.IsBook) return new EbookReading(null, check.Reason ?? "The file isn't a book.");

        var path = EbookPathNames.Read(file.Root, file.Path, file.SharesFolder, customPattern);
        Contents contents;
        try
        {
            contents = check.Format switch
            {
                BookFileFormat.Epub => ReadEpub(file.Path),
                BookFileFormat.Mobi or BookFileFormat.Azw3 => ReadKindle(file.Path),
                BookFileFormat.Pdf => await ReadPdfAsync(file.Path, path, cancellationToken),
                _ => throw new BookFileException(BookFileProblem.Unsupported, $"Vora can't read {NameOf(check.Format)} files.")
            };
        }
        catch (BookFileException ex) when (ex.Problem == BookFileProblem.Protected)
        {
            contents = new Contents(BookMetadata.Empty, null, true);
        }
        catch (BookFileException ex)
        {
            return new EbookReading(null, ex.Message);
        }

        var folder = FolderOf(file);
        var ownsFolder = OwnsFolder(file);
        var details = WithCalibreDetails(contents.Details, folder, ownsFolder);
        var identity = EbookIdentities.Resolve(path, details, Path.GetFileNameWithoutExtension(file.Path));

        return new EbookReading(new EbookScanRecord
        {
            LibraryId = libraryId,
            FolderPath = folder,
            Identity = identity,
            FilePath = file.Path,
            SizeBytes = LinkedFiles.SizeOnDisk(file.Path) ?? 0,
            Container = check.Format.ToString().ToLowerInvariant(),
            IsProtected = contents.IsProtected,
            Overview = BookText.Plain(details.Description),
            Publisher = details.Publisher,
            Language = details.Languages.FirstOrDefault(language => !string.IsNullOrWhiteSpace(language) && !language.StartsWith("und", StringComparison.OrdinalIgnoreCase)),
            Genres = FileGenres.Clean(details.Subjects),
            CoverUrl = (contents.Cover is { } cover ? covers.Save(cover.Content, cover.Extension, file.Path) : null) ?? (ownsFolder ? covers.SaveFromFolder(folder) : null)
        }, null);
    }

    public IReadOnlyList<string> ReadGenres(EbookFile file)
    {
        BookMetadata own;
        try
        {
            own = DetailsIn(file.Path);
        }
        catch (BookFileException)
        {
            own = BookMetadata.Empty;
        }
        return FileGenres.Clean(WithCalibreDetails(own, FolderOf(file), OwnsFolder(file)).Subjects);
    }

    private static BookMetadata DetailsIn(string path)
    {
        switch (BookFileSniffer.Check(path).Format)
        {
            case BookFileFormat.Epub:
                using (var epub = EpubFile.Open(path)) return epub.Book.Metadata;
            case BookFileFormat.Mobi or BookFileFormat.Azw3:
                using (var kindle = KindleFile.Open(path)) return kindle.Metadata;
            default:
                return BookMetadata.Empty;
        }
    }

    private static string FolderOf(EbookFile file) => Path.GetDirectoryName(file.Path) ?? file.Root;

    private static bool OwnsFolder(EbookFile file) =>
        !file.SharesFolder && !string.Equals(FolderOf(file).TrimEnd('/', '\\'), file.Root.TrimEnd('/', '\\'), StringComparison.Ordinal);

    private static Contents ReadEpub(string path)
    {
        using var book = EpubFile.Open(path);
        return new Contents(book.Book.Metadata, CoverOf(book.ReadCover), book.Protection != BookProtection.None);
    }

    private static Contents ReadKindle(string path)
    {
        using var book = KindleFile.Open(path);
        return new Contents(book.Metadata, CoverOf(book.ReadCover), book.Protection != BookProtection.None);
    }

    private async Task<Contents> ReadPdfAsync(string path, BookPathDetails named, CancellationToken cancellationToken)
    {
        var facts = await pdf.GetFactsAsync(path, cancellationToken);
        if (facts.PageCount == 0) throw new BookFileException(BookFileProblem.Damaged, "The PDF has no pages.");
        return new Contents(PdfDetails.From(facts, named, Path.GetFileNameWithoutExtension(path)), await FirstPageAsync(path, cancellationToken), false);
    }

    private async Task<BookImage?> FirstPageAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            return BookImage.Read(await pdf.DrawAsync(path, 0, CoverWidth, cancellationToken));
        }
        catch (BookFileException)
        {
            return null;
        }
    }

    private static BookImage? CoverOf(Func<BookImage?> read)
    {
        try
        {
            return read();
        }
        catch (BookFileException)
        {
            return null;
        }
    }

    private static BookMetadata WithCalibreDetails(BookMetadata own, string folder, bool ownsFolder)
    {
        if (!ownsFolder && string.IsNullOrWhiteSpace(own.Title)) return own;
        if (CalibreDetails(folder) is not { } calibre) return own;
        if (!ownsFolder && BookNames.TitleKey(calibre.Title) != BookNames.TitleKey(own.Title)) return own;

        return own with
        {
            Title = calibre.Title ?? own.Title,
            Subtitle = calibre.Subtitle ?? own.Subtitle,
            Creators = calibre.Creators.Count > 0 ? calibre.Creators : own.Creators,
            Languages = calibre.Languages.Count > 0 ? calibre.Languages : own.Languages,
            Isbns = calibre.Isbns.Count > 0 ? calibre.Isbns : own.Isbns,
            Asin = calibre.Asin ?? own.Asin,
            Publisher = calibre.Publisher ?? own.Publisher,
            Published = calibre.Published ?? own.Published,
            Description = calibre.Description ?? own.Description,
            Series = calibre.Series.Count > 0 ? calibre.Series : own.Series,
            Subjects = calibre.Subjects.Count > 0 ? calibre.Subjects : own.Subjects
        };
    }

    private static BookMetadata? CalibreDetails(string folder)
    {
        try
        {
            var file = new FileInfo(Path.Combine(folder, CalibreDetailsName));
            return file is { Exists: true, Length: > 0 and <= LargestDetailsBytes } ? OpfReader.ReadMetadata(File.ReadAllBytes(file.FullName)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BookFileException)
        {
            return null;
        }
    }

    private static string NameOf(BookFileFormat format) => format switch
    {
        BookFileFormat.KindlePrintReplica => "Kindle Print Replica",
        BookFileFormat.KindleTopaz => "Kindle Topaz",
        BookFileFormat.KindleKfx => "Kindle KFX",
        _ => format.ToString()
    };
}

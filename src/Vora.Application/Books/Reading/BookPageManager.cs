using System.Globalization;
using Microsoft.Extensions.Logging;
using Vora.Application.Books.Files;
using Vora.Application.Books.Scanning;
using Vora.Application.Books.ViewModels;
using Vora.Application.Comics;
using Vora.Application.Comics.Pdf;
using Vora.Application.Media;
using Vora.Application.Streaming;
using Vora.Domain.Enums;

namespace Vora.Application.Books.Reading;

public sealed record BookPagesAnswer(BookPagesVM? Pages, string? WhyNot);

public interface IBookPageManager
{
    Task<BookPagesAnswer> GetPagesAsync(Guid bookId, Guid? fileId, int? largestSide, ReadingStateVM? state, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ComicPageImage?> OpenPageAsync(string token, int index, int? width, CancellationToken cancellationToken = default);
}

public sealed class BookPageManager(IBookRepository books, IComicReader reader, IPdfPages pdf, IStreamingTokenSigner signer, ILogger<BookPageManager> logger) : IBookPageManager
{
    public const string HasNoPages = "This book has no PDF. Open it as an e-book.";

    private const string Scope = "book-pages";
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(24);

    public async Task<BookPagesAnswer> GetPagesAsync(Guid bookId, Guid? fileId, int? largestSide, ReadingStateVM? state, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (await books.GetFactsAsync(bookId, access, cancellationToken) is not { Format: BookFormat.EBook }) return new BookPagesAnswer(null, null);

        var files = (await books.GetFilesAsync(bookId, cancellationToken)).Where(file => IsPdf(file) && (fileId == null || file.Id == fileId)).ToList();
        if (files.Count == 0) return new BookPagesAnswer(null, HasNoPages);

        string? whyNot = null;
        foreach (var file in files.Where(file => File.Exists(file.Path)))
        {
            using var inBook = logger.BeginScope(EbookOpener.About(bookId, file.Path));
            try
            {
                var pages = await reader.GetPagesAsync(file.Path, cancellationToken);
                var facts = await pdf.GetFactsAsync(file.Path, cancellationToken);
                var side = largestSide is { } limit ? Math.Max(limit, ComicPageWidths.SmallestSide) : int.MaxValue;
                var root = $"/api/books/pages/{signer.Sign(Scope, $"{bookId:N}|{file.Id:N}", Ttl)}";
                return new BookPagesAnswer(new BookPagesVM
                {
                    BookId = bookId,
                    FileId = file.Id,
                    StartPage = state is { IsFinished: false } ? BookPagePlaces.PageFor(state.Locator, state.Progress, pages.Count) : 0,
                    ExpiresAt = DateTime.UtcNow.Add(Ttl),
                    Pages = pages.Select(page => Describe(page, root, side)).ToList(),
                    Contents = facts.Contents.Select(entry => new BookContentsEntryVM { Title = entry.Title, PageIndex = entry.Page, Depth = entry.Depth }).ToList()
                }, null);
            }
            catch (BookFileException ex)
            {
                logger.LogWarning("Could not open {FilePath} for reading: {Reason}", file.Path, ex.Message);
                whyNot ??= ex.Message;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Could not open {FilePath} for reading.", file.Path);
                whyNot ??= EbookOpener.CouldNotBeRead;
            }
        }
        return new BookPagesAnswer(null, whyNot ?? EbookOpener.FileIsGone);
    }

    public async Task<ComicPageImage?> OpenPageAsync(string token, int index, int? width, CancellationToken cancellationToken = default)
    {
        if (index < 0
            || width is <= 0
            || !signer.TryVerify(token, Scope, out var payload)
            || payload.Split('|') is not [var book, var file]
            || !Guid.TryParse(book, out var bookId)
            || !Guid.TryParse(file, out var fileId)
            || (await books.GetFilesAsync(bookId, cancellationToken)).FirstOrDefault(f => f.Id == fileId) is not { } part)
        {
            return null;
        }

        using var inBook = logger.BeginScope(EbookOpener.About(bookId, part.Path));
        try
        {
            return await reader.GetPageAsync(part.Path, index, width, cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is BookFileException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not draw page {Page} of {FilePath}: {Reason}", index + 1, part.Path, ex.Message);
            return null;
        }
    }

    internal static bool IsPdf(BookFile file) => Path.GetExtension(file.Path).Equals($".{EbookFormats.Pdf}", StringComparison.OrdinalIgnoreCase);

    private static BookPageImageVM Describe(ComicPage page, string root, int largestSide)
    {
        var medium = page.IsReadable ? page.Width * ComicPageWidths.MediumHeight / page.Height : ComicPageWidths.MediumHeight;
        return new BookPageImageVM
        {
            Index = page.Index,
            Width = page.Width,
            Height = page.Height,
            IsDoublePage = page.IsDoublePage,
            SmallUrl = Address(ComicPageWidths.SmallWidth),
            MediumUrl = Address(ComicPageWidths.StepWithin(page, medium, largestSide)),
            LargeUrl = Address(ComicPageWidths.StepWithin(page, page.IsDoublePage ? ComicPageWidths.LargeWidth * 2 : ComicPageWidths.LargeWidth, largestSide)),
            ZoomUrl = Address(ComicPageWidths.StepWithin(page, ComicPageWidths.Steps[^1], largestSide))
        };

        string Address(int width) => string.Create(CultureInfo.InvariantCulture, $"{root}/{page.Index}?w={width}");
    }
}

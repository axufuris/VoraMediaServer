using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vora.Application.Books.Files;
using Vora.Application.Books.Reading.Documents;
using Vora.Application.Logging;
using Vora.Application.Settings;

namespace Vora.Application.Books.Reading;

public sealed record EbookOpening(Guid? FileId, string? WhyNot);

public interface IEbookOpener
{
    Task<EbookOpening> FindReadableFileAsync(Guid bookId, CancellationToken cancellationToken = default);
    Task<EbookContent?> ReadAsync(Ebook book, string pathInBook, bool withSentences = false, CancellationToken cancellationToken = default);
    Task<EbookContent?> ReadDocumentAsync(Ebook book, string pathInBook, bool withSentences = false, CancellationToken cancellationToken = default);
    Task<EbookContent?> ReadTvPictureAsync(Ebook book, string pathInBook, int? side, CancellationToken cancellationToken = default);
    Task<EbookContent?> ReadSpokenPagesAsync(Ebook book, CancellationToken cancellationToken = default);
    Task<Ebook?> OpenAsync(Guid bookId, Guid fileId, CancellationToken cancellationToken = default);
}

public sealed class EbookOpener(
    IBookRepository books, IEbookShelf shelf, IOptions<StoragePathsOptions> paths, ILogger<EbookOpener> logger) : IEbookOpener
{
    private static readonly JsonSerializerOptions SpokenJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public const string FileIsGone = "The book's file can't be found. It may have been moved or its drive may be offline.";
    public const string OpensAsPages = "This book is a PDF, and this app can't show PDFs yet. Updating the app may help.";
    public const string CouldNotBeRead = "The book's file could not be read.";

    public async Task<EbookOpening> FindReadableFileAsync(Guid bookId, CancellationToken cancellationToken = default)
    {
        string? whyNot = null;
        foreach (var file in await books.GetFilesAsync(bookId, cancellationToken))
        {
            if (!File.Exists(file.Path)) continue;
            if (BookPageManager.IsPdf(file))
            {
                whyNot ??= OpensAsPages;
                continue;
            }
            using var inBook = logger.BeginScope(About(bookId, file.Path));
            try
            {
                await OpenFileAsync(file.Path, cancellationToken);
                return new EbookOpening(file.Id, null);
            }
            catch (BookFileException ex)
            {
                logger.LogWarning("Could not open {FilePath} for reading: {Reason}", file.Path, ex.Message);
                whyNot ??= ex.Message;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Could not open {FilePath} for reading.", file.Path);
                whyNot ??= CouldNotBeRead;
            }
        }
        return new EbookOpening(null, whyNot ?? FileIsGone);
    }

    public async Task<Ebook?> OpenAsync(Guid bookId, Guid fileId, CancellationToken cancellationToken = default)
    {
        if ((await books.GetFilesAsync(bookId, cancellationToken)).FirstOrDefault(f => f.Id == fileId) is not { } file) return null;
        using var inBook = logger.BeginScope(About(bookId, file.Path));
        try
        {
            return await OpenFileAsync(file.Path, cancellationToken);
        }
        catch (Exception ex) when (ex is BookFileException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not open {FilePath} for reading.", file.Path);
            return null;
        }
    }

    public Task<EbookContent?> ReadAsync(Ebook book, string pathInBook, bool withSentences = false, CancellationToken cancellationToken = default) =>
        ReadAsync(book, pathInBook, () => withSentences ? book.ReadWithSentences(pathInBook, cancellationToken) : book.Read(pathInBook, cancellationToken), cancellationToken);

    public Task<EbookContent?> ReadDocumentAsync(Ebook book, string pathInBook, bool withSentences = false, CancellationToken cancellationToken = default) =>
        ReadAsync(book, pathInBook, () => (withSentences ? book.ReadDocumentWithSentences(pathInBook, cancellationToken) : book.ReadDocument(pathInBook, cancellationToken)) is { } document ? new EbookContent(document.ToJson(), ReadingDocument.MediaType) : null, cancellationToken);

    public Task<EbookContent?> ReadTvPictureAsync(Ebook book, string pathInBook, int? side, CancellationToken cancellationToken = default) =>
        ReadAsync(book, pathInBook, () => book.ReadPicture(pathInBook) is { } picture ? TvPicture.Fit(picture, side) : null, cancellationToken);

    public Task<EbookContent?> ReadSpokenPagesAsync(Ebook book, CancellationToken cancellationToken = default) =>
        ReadAsync(book, EbookNarrationAddresses.TimesName, () => new EbookContent(JsonSerializer.SerializeToUtf8Bytes(book.SpokenPages(cancellationToken), SpokenJson), EbookNarrationAddresses.TimesType), cancellationToken);

    private async Task<EbookContent?> ReadAsync(Ebook book, string pathInBook, Func<EbookContent?> read, CancellationToken cancellationToken)
    {
        using var inBook = logger.BeginScope(new LogSubject { Item = Path.GetFileName(book.FilePath), Job = ReadingJobs.Reading });
        try
        {
            return await Task.Run(read, cancellationToken);
        }
        catch (Exception ex) when (ex is BookFileException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not read {PathInBook} of {FilePath}.", pathInBook, book.FilePath);
            return null;
        }
    }

    internal static LogSubject About(Guid bookId, string path) => new() { Item = Path.GetFileName(path), ItemId = bookId, Job = ReadingJobs.Reading };

    private Task<Ebook> OpenFileAsync(string path, CancellationToken cancellationToken) =>
        Task.Run(() => shelf.Open(path, StorageRoots.ConvertedBooks(paths.Value), cancellationToken), cancellationToken);
}

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vora.Application.Books.Files;
using Vora.Application.Settings;

namespace Vora.Application.Books.Reading;

public sealed record EbookOpening(Guid? FileId, string? WhyNot);

public interface IEbookOpener
{
    Task<EbookOpening> FindReadableFileAsync(Guid bookId, CancellationToken cancellationToken = default);
    Task<EbookContent?> ReadAsync(Ebook book, string pathInBook, bool withSentences = false, CancellationToken cancellationToken = default);
    Task<Ebook?> OpenAsync(Guid bookId, Guid fileId, CancellationToken cancellationToken = default);
}

public sealed class EbookOpener(
    IBookRepository books, IEbookShelf shelf, IOptions<StoragePathsOptions> paths, ILogger<EbookOpener> logger) : IEbookOpener
{
    public const string FileIsGone = "The book's file can't be found. It may have been moved or its drive may be offline.";
    public const string CouldNotBeRead = "The book's file could not be read.";

    public async Task<EbookOpening> FindReadableFileAsync(Guid bookId, CancellationToken cancellationToken = default)
    {
        string? whyNot = null;
        foreach (var file in await books.GetFilesAsync(bookId, cancellationToken))
        {
            if (!File.Exists(file.Path)) continue;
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

    public async Task<EbookContent?> ReadAsync(Ebook book, string pathInBook, bool withSentences = false, CancellationToken cancellationToken = default)
    {
        try
        {
            return await Task.Run(() => withSentences ? book.ReadWithSentences(pathInBook, cancellationToken) : book.Read(pathInBook, cancellationToken), cancellationToken);
        }
        catch (Exception ex) when (ex is BookFileException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not read {PathInBook} of an ebook.", pathInBook);
            return null;
        }
    }

    private Task<Ebook> OpenFileAsync(string path, CancellationToken cancellationToken) =>
        Task.Run(() => shelf.Open(path, StorageRoots.ConvertedBooks(paths.Value), cancellationToken), cancellationToken);
}

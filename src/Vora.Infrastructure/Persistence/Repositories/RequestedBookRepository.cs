using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vora.Application.Requests;
using Vora.Domain.Entities.Books;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class RequestedBookRepository(VoraDbContext context) : IRequestedBookRepository
{
    private static readonly Expression<Func<Book, BookOnShelf>> OnShelf = book => new BookOnShelf(
        book.Id,
        book.Format,
        book.Title, book.Authors, book.Asin, book.OpenLibraryWorkId);

    public Task<List<BookOnShelf>> GetAsync(IReadOnlyCollection<Guid> bookIds, CancellationToken cancellationToken = default) =>
        context.Books.AsNoTracking()
            .Where(book => bookIds.Contains(book.Id) && book.MissingSince == null)
            .OrderBy(book => book.Id)
            .Select(OnShelf)
            .ToListAsync(cancellationToken);

    public Task<List<BookOnShelf>> FindCandidatesAsync(RequestedBook book, CancellationToken cancellationToken = default)
    {
        var (asin, work) = (book.Asin, book.OpenLibraryWorkId);
        var words = LongestWord(book.MainTitle);
        return context.Books.AsNoTracking()
            .Where(shelved => shelved.MissingSince == null)
            .Where(shelved => asin != null && shelved.Asin == asin
                || work != null && shelved.OpenLibraryWorkId != null && shelved.OpenLibraryWorkId.EndsWith(work)
                || words != null && shelved.Title.ToLower().Contains(words))
            .OrderBy(shelved => shelved.Id)
            .Select(OnShelf)
            .ToListAsync(cancellationToken);
    }

    private static string? LongestWord(string title) => title
        .ToLowerInvariant()
        .Split(title.Where(character => !char.IsAsciiLetterOrDigit(character)).Distinct().ToArray(), StringSplitOptions.RemoveEmptyEntries)
        .Where(word => word.All(char.IsAsciiLetterOrDigit))
        .OrderByDescending(word => word.Length)
        .FirstOrDefault();
}

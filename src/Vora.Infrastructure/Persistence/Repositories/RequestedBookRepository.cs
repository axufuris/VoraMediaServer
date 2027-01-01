using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vora.Application.Requests;
using Vora.Domain.Entities.Books;
using Vora.Domain.Enums;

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

    public Task<ComicRunToComplete?> GetComicRunAsync(Guid runId, CancellationToken cancellationToken = default) =>
        context.ComicRuns.AsNoTracking()
            .Where(run => run.Id == runId)
            .Select(run => new ComicRunToComplete(
                run.Id,
                run.ComicSeries.Title,
                run.ComicVineId,
                run.StartYear ?? (run.VolumeNumber == null || run.VolumeNumber == 1 ? run.ComicSeries.StartYear : null),
                run.Issues
                    .Where(issue => issue.MissingSince == null && issue.Kind == ComicIssueKind.Issue)
                    .OrderBy(issue => issue.Id)
                    .Select(issue => new ComicIssueNumbers(issue.Number, issue.NumberEnd))
                    .ToList()))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<Guid?> FindComicSeriesAsync(RequestedComic comic, CancellationToken cancellationToken = default)
    {
        var (id, key, year) = (comic.ComicVineId, comic.SeriesKey, comic.Year);
        var runs = context.ComicRuns.AsNoTracking()
            .Where(run => run.Issues.Any(issue => issue.MissingSince == null))
            .Where(run => run.ComicVineId == id
                || run.ComicVineId == null && year != null && key != string.Empty && (run.ComicSeries.SeriesKey == key || run.ComicSeries.OtherNames.Any(name => name.SeriesKey == key))
                    && (run.StartYear ?? (run.VolumeNumber == null || run.VolumeNumber == 1 ? run.ComicSeries.StartYear : null)) == year)
            .OrderBy(run => run.ComicVineId == id ? 0 : 1)
            .ThenBy(run => run.Id);
        if (comic.IssueNumber is not { } number) return await runs.Select(run => (Guid?)run.ComicSeriesId).FirstOrDefaultAsync(cancellationToken);

        var shelved = await runs
            .Select(run => new
            {
                run.ComicSeriesId,
                Issues = run.Issues
                    .Where(issue => issue.MissingSince == null && issue.Kind == ComicIssueKind.Issue)
                    .OrderBy(issue => issue.Id)
                    .Select(issue => new ComicIssueNumbers(issue.Number, issue.NumberEnd))
                    .ToList()
            })
            .ToListAsync(cancellationToken);
        return shelved.FirstOrDefault(run => run.Issues.Exists(issue => issue.Holds(number)))?.ComicSeriesId;
    }

    private static string? LongestWord(string title) => title
        .ToLowerInvariant()
        .Split(title.Where(character => !char.IsAsciiLetterOrDigit(character)).Distinct().ToArray(), StringSplitOptions.RemoveEmptyEntries)
        .Where(word => word.All(char.IsAsciiLetterOrDigit))
        .OrderByDescending(word => word.Length)
        .FirstOrDefault();
}

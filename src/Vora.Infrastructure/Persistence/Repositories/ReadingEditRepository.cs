using Microsoft.EntityFrameworkCore;
using Vora.Application.Books;
using Vora.Application.Books.Details;
using Vora.Application.Books.Editing;
using Vora.Application.Comics.Details;
using Vora.Application.Metadata;
using Vora.Application.Posters;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class ReadingEditRepository(VoraDbContext context, ReferenceWriteGate gate) : IReadingEditRepository
{
    private const int LongestPublisher = 256;
    private const int LongestLanguage = 16;
    private const int LongestRating = 32;

    private static readonly MediaCastRole[] ComicRoles =
    [
        MediaCastRole.Writer, MediaCastRole.Penciller, MediaCastRole.Inker, MediaCastRole.Colorist,
        MediaCastRole.Letterer, MediaCastRole.CoverArtist, MediaCastRole.Editor, MediaCastRole.Translator
    ];

    private readonly BookReferences _books = new(context);
    private readonly ComicReferences _comics = new(context);

    public async Task<BookEdits?> GetBookAsync(Guid bookId, CancellationToken cancellationToken = default)
    {
        var book = await context.Books.AsNoTracking().Include(b => b.Series).Include(b => b.Cast).ThenInclude(c => c.Actor).FirstOrDefaultAsync(b => b.Id == bookId, cancellationToken);
        return book == null ? null : new BookEdits
        {
            Title = book.Title,
            SortTitle = book.SortTitle,
            Subtitle = book.Subtitle,
            Overview = book.Overview,
            Authors = Names(book, MediaCastRole.Author),
            Narrators = Names(book, MediaCastRole.Narrator),
            SeriesName = book.Series?.Name,
            SeriesPosition = book.SeriesPosition,
            Publisher = book.Publisher,
            ReleaseDate = book.ReleaseDate,
            Language = book.Language,
            AgeRating = book.ContentRating,
            Genres = book.GenreNames ?? [],
            CoverUrl = book.PosterUrl,
            LockedFields = Locks(book, EditableFields.Book)
        };
    }

    public async Task<ComicSeriesEdits?> GetComicSeriesAsync(Guid seriesId, CancellationToken cancellationToken = default)
    {
        var series = await context.ComicSeries.AsNoTracking().FirstOrDefaultAsync(s => s.Id == seriesId, cancellationToken);
        return series == null ? null : new ComicSeriesEdits
        {
            Title = series.Title,
            SortTitle = series.SortTitle,
            Overview = series.Overview,
            Publisher = series.Publisher,
            ReleaseDate = series.ReleaseDate,
            AgeRating = series.ContentRating,
            Direction = series.Direction,
            CoverUrl = series.PosterUrl,
            LockedFields = Locks(series, EditableFields.ComicSeries)
        };
    }

    public async Task<ComicIssueEdits?> GetComicIssueAsync(Guid issueId, CancellationToken cancellationToken = default)
    {
        var issue = await context.ComicIssues.AsNoTracking().Include(i => i.Cast).ThenInclude(c => c.Actor).FirstOrDefaultAsync(i => i.Id == issueId, cancellationToken);
        return issue == null ? null : new ComicIssueEdits
        {
            Title = issue.Title,
            SortTitle = issue.SortTitle,
            StoryTitle = issue.StoryTitle,
            Overview = issue.Overview,
            Publisher = issue.Publisher,
            ReleaseDate = issue.ReleaseDate,
            AgeRating = issue.ContentRating,
            Direction = issue.Direction,
            Credits = ComicRoles.Select(role => new ComicCreditEdit { Role = role.ToString(), Names = Names(issue, role) }).ToList(),
            Genres = issue.Keywords ?? [],
            CoverUrl = issue.PosterUrl,
            LockedFields = Locks(issue, EditableFields.ComicIssue)
        };
    }

    public Task<SavedEdit?> SaveBookAsync(Guid bookId, BookEdits edits, CancellationToken cancellationToken = default) =>
        WithinGateAsync(async () =>
        {
            var book = await context.Books.Include(b => b.Series).Include(b => b.Cast).ThenInclude(c => c.Actor).FirstOrDefaultAsync(b => b.Id == bookId, cancellationToken);
            if (book == null) return null;

            var changed = new List<string>();
            if (book.Subtitle != edits.Subtitle) changed.Add(BookDetail.Subtitle);
            if (book.Overview != edits.Overview) changed.Add(BookDetail.Overview);
            if (book.Publisher != edits.Publisher) changed.Add(BookDetail.Publisher);
            if (book.Language != edits.Language) changed.Add(BookDetail.Language);
            if (book.ReleaseDate != edits.ReleaseDate) changed.Add(BookDetail.ReleaseDate);
            if (book.Title != edits.Title) changed.Add(BookDetail.Title);

            ApplyTitle(book, edits.Title, edits.SortTitle);
            book.Subtitle = BookReferences.Limited(edits.Subtitle, BookReferences.LongestTitle);
            book.Overview = edits.Overview;
            book.Publisher = BookReferences.Limited(edits.Publisher, LongestPublisher);
            book.Language = BookReferences.Limited(edits.Language, LongestLanguage);
            book.ReleaseDate = edits.ReleaseDate;
            book.ContentRating = BookReferences.Limited(edits.AgeRating, LongestRating);
            if (!edits.Genres.SequenceEqual(book.GenreNames ?? []))
            {
                book.GenreNames = edits.Genres;
                changed.Add(BookDetail.Genres);
            }
            if (edits.SeriesName != book.Series?.Name || edits.SeriesPosition != book.SeriesPosition)
            {
                book.SeriesId = edits.SeriesName == null ? null : await SeriesIdAsync(edits.SeriesName, edits.Authors.FirstOrDefault(), book, cancellationToken);
                book.SeriesPosition = edits.SeriesName == null || edits.SeriesPosition is not { } position ? null : Math.Round(Math.Clamp(position, 0, 99_999), 2);
                changed.Add(BookDetail.Series);
            }

            var people = MediaCastRole.None;
            if (!edits.Authors.SequenceEqual(Names(book, MediaCastRole.Author)))
            {
                people |= MediaCastRole.Author;
                changed.Add(BookDetail.Authors);
            }
            if (!edits.Narrators.SequenceEqual(Names(book, MediaCastRole.Narrator)))
            {
                people |= MediaCastRole.Narrator;
                changed.Add(BookDetail.Narrators);
            }
            if (people != MediaCastRole.None) await _books.SetPeopleAsync(book, edits.Authors, edits.Narrators, people, cancellationToken);

            var formerCover = ApplyCover(book, edits.CoverUrl);
            if (formerCover != null) changed.Add(BookDetail.Cover);
            ApplyLocks(book, EditableFields.Book, edits.LockedFields);
            await TakeFromCatalogsAsync(context.CatalogLinks.Where(l => l.MediaItemId == bookId), changed, cancellationToken);
            return new SavedEdit(null, formerCover);
        }, cancellationToken);

    public Task<SavedEdit?> SaveComicSeriesAsync(Guid seriesId, ComicSeriesEdits edits, CancellationToken cancellationToken = default) =>
        WithinGateAsync(async () =>
        {
            var series = await context.ComicSeries.FirstOrDefaultAsync(s => s.Id == seriesId, cancellationToken);
            if (series == null) return null;

            var changed = new List<string>();
            if (series.Overview != edits.Overview) changed.Add(ComicDetail.Overview);
            if (series.Publisher != edits.Publisher) changed.Add(ComicDetail.Publisher);

            var formerTitle = series.Title;
            ApplyTitle(series, edits.Title, edits.SortTitle);
            if (series.Title != formerTitle) await ReadingNames.RenamedAsync(context, series, formerTitle, cancellationToken);
            series.Overview = edits.Overview;
            series.Publisher = BookReferences.Limited(edits.Publisher, LongestPublisher);
            series.ReleaseDate = edits.ReleaseDate;
            series.ContentRating = BookReferences.Limited(edits.AgeRating, LongestRating);
            series.Direction = edits.Direction;
            var formerCover = ApplyCover(series, edits.CoverUrl);
            ApplyLocks(series, EditableFields.ComicSeries, edits.LockedFields);
            await TakeFromCatalogsAsync(context.CatalogLinks.Where(l => context.ComicRuns.Any(r => r.ComicSeriesId == seriesId && r.Id == l.ComicRunId)), changed, cancellationToken);
            return new SavedEdit(seriesId, formerCover);
        }, cancellationToken);

    public Task<SavedEdit?> SaveComicIssueAsync(Guid issueId, ComicIssueEdits edits, CancellationToken cancellationToken = default) =>
        WithinGateAsync(async () =>
        {
            var issue = await context.ComicIssues.Include(i => i.Cast).ThenInclude(c => c.Actor).FirstOrDefaultAsync(i => i.Id == issueId, cancellationToken);
            if (issue == null) return null;

            var changed = new List<string>();
            if (issue.StoryTitle != edits.StoryTitle) changed.Add(ComicDetail.StoryTitle);
            if (issue.Overview != edits.Overview) changed.Add(ComicDetail.Overview);
            if (issue.Publisher != edits.Publisher) changed.Add(ComicDetail.Publisher);
            if (issue.ReleaseDate != edits.ReleaseDate) changed.Add(ComicDetail.ReleaseDate);
            if (issue.ContentRating != edits.AgeRating) changed.Add(ComicDetail.AgeRating);

            ApplyTitle(issue, edits.Title, edits.SortTitle);
            issue.StoryTitle = BookReferences.Limited(edits.StoryTitle, BookReferences.LongestTitle);
            issue.Overview = edits.Overview;
            issue.Publisher = BookReferences.Limited(edits.Publisher, LongestPublisher);
            issue.ReleaseDate = edits.ReleaseDate;
            issue.ContentRating = BookReferences.Limited(edits.AgeRating, LongestRating);
            issue.Direction = edits.Direction;
            if (!edits.Genres.SequenceEqual(issue.Keywords ?? [])) issue.Keywords = edits.Genres;

            var wanted = ComicRoles.ToDictionary(role => role, role => edits.Credits.Where(c => string.Equals(c.Role, role.ToString(), StringComparison.OrdinalIgnoreCase)).SelectMany(c => c.Names).ToList());
            if (ComicRoles.Any(role => !wanted[role].SequenceEqual(Names(issue, role))))
            {
                await _comics.SetPeopleAsync(issue, wanted.SelectMany(credit => credit.Value.Select(name => (name, credit.Key))), cancellationToken);
                changed.Add(ComicDetail.People);
            }

            var formerCover = ApplyCover(issue, edits.CoverUrl);
            ApplyLocks(issue, EditableFields.ComicIssue, edits.LockedFields);
            await TakeFromCatalogsAsync(context.CatalogLinks.Where(l => l.MediaItemId == issueId), changed, cancellationToken);
            return new SavedEdit(issue.ComicSeriesId, formerCover);
        }, cancellationToken);

    private async Task<Guid> SeriesIdAsync(string name, string? author, Book book, CancellationToken cancellationToken)
    {
        if (book.Series != null && string.Equals(book.Series.Name, name, StringComparison.Ordinal)) return book.Series.Id;
        var key = BookNames.SeriesKey(name, author);
        if (!await context.BookSeries.AnyAsync(s => s.MatchKey == key || s.OtherNames.Any(n => n.MatchKey == key), cancellationToken))
        {
            var exactly = LikePattern.Exactly(name);
            var sameName = await context.BookSeries.Where(s => EF.Functions.ILike(s.Name, exactly)).OrderBy(s => s.Id).Select(s => s.Id).Take(2).ToListAsync(cancellationToken);
            if (sameName.Count == 1) return sameName[0];
        }
        return (await _books.EnsureSeriesAsync(name, author, cancellationToken)).Id;
    }

    private static List<string> Names(MediaItem item, MediaCastRole role) =>
        item.Cast.Where(c => c.Roles.HasFlag(role)).OrderBy(c => c.Order).Select(c => c.Actor.Name).ToList();

    private static List<string> Locks(MediaItem item, IReadOnlyList<string> editable) => editable.Where(item.IsLocked).ToList();

    private static void ApplyLocks(MediaItem item, IReadOnlyList<string> editable, IReadOnlyList<string> wanted) =>
        item.LockedFields = item.LockedFields.Where(field => !editable.Contains(field, StringComparer.OrdinalIgnoreCase)).Concat(wanted).ToList();

    private static void ApplyTitle(MediaItem item, string title, string? sortTitle)
    {
        var followsTitle = item.SortTitle == sortTitle && item.SortTitle == BookNames.SortTitle(item.Title);
        item.Title = BookReferences.Limit(title, BookReferences.LongestTitle);
        item.SortTitle = sortTitle == null || followsTitle ? BookNames.SortTitle(item.Title) : BookReferences.Limit(sortTitle, BookReferences.LongestTitle);
    }

    private static string? ApplyCover(MediaItem item, string? coverUrl)
    {
        if (string.IsNullOrWhiteSpace(coverUrl) || coverUrl == item.PosterUrl || OverlayAddress.Is(coverUrl)) return null;
        var former = item.PosterUrl ?? string.Empty;
        item.PosterUrl = coverUrl;
        item.OriginalPosterUrl = coverUrl;
        item.LastOverlayGeneratedAt = null;
        return former;
    }

    private static async Task TakeFromCatalogsAsync(IQueryable<CatalogLink> links, List<string> changed, CancellationToken cancellationToken)
    {
        if (changed.Count == 0) return;
        foreach (var link in await links.ToListAsync(cancellationToken)) link.Supplied = link.Supplied.Where(detail => !changed.Contains(detail)).ToList();
    }

    private async Task<SavedEdit?> WithinGateAsync(Func<Task<SavedEdit?>> save, CancellationToken cancellationToken)
    {
        SavedEdit? saved = null;
        await gate.RunAsync(async () =>
        {
            context.ChangeTracker.Clear();
            try
            {
                await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
                saved = await save();
                await context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            finally
            {
                context.ChangeTracker.Clear();
            }
        });
        return saved;
    }
}

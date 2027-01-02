using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Vora.Application.Books;
using Vora.Application.Books.Details;
using Vora.Application.Books.Joining;
using Vora.Application.Books.Scanning;
using Vora.Application.Metadata;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;

namespace Vora.Infrastructure.Persistence.Repositories;

public class BookDetailsRepository(VoraDbContext context, ReferenceWriteGate gate) : IBookDetailsRepository
{
    private const int LongestPublisher = 256;
    private const int FewestRatings = 5;
    private const int LongestBiography = 20_000;

    private readonly BookReferences _references = new(context);

    public Task<List<Guid>> GetDueAsync(Guid libraryId, IReadOnlyCollection<string> providerIds, DateTime askAgainBefore, DateTime? refreshedBefore, CancellationToken cancellationToken = default) =>
        context.Books
            .AsNoTracking()
            .Where(b => b.LibraryId == libraryId && b.MissingSince == null)
            .Where(b => context.CatalogLinks.Count(l => l.MediaItemId == b.Id
                && providerIds.Contains(l.ProviderId)
                && (l.ExternalId != null && l.CheckedAt > CatalogTimes.AskNow || l.CheckedAt >= askAgainBefore)
                && (refreshedBefore == null || l.CheckedAt >= refreshedBefore)) < providerIds.Count)
            .OrderByDescending(b => b.AddedAt)
            .ThenBy(b => b.Id)
            .Select(b => b.Id)
            .ToListAsync(cancellationToken);

    public async Task<List<Guid>> GetToAskAgainAsync(Guid libraryId, IReadOnlyCollection<string> providerIds, DateTime matchedBefore, CancellationToken cancellationToken = default)
    {
        var outdated = await context.CatalogLinks
            .Where(l => l.CheckedAt < matchedBefore && providerIds.Contains(l.ProviderId) && context.Books.Any(b => b.Id == l.MediaItemId && b.LibraryId == libraryId && b.MissingSince == null))
            .Select(l => l.MediaItemId)
            .ToListAsync(cancellationToken);
        if (outdated.Count == 0) return [];

        var books = await context.Books.AsNoTracking()
            .Where(b => b.MissingSince == null && b.Authors != null)
            .Select(b => new { b.Id, b.LibraryId, b.Authors, b.Format, b.WorkId })
            .ToListAsync(cancellationToken);
        var waiting = outdated.OfType<Guid>().ToHashSet();
        return BooksToAskAgain.Find(books.Select(b => new KnownBook(b.Id, b.LibraryId, BookNames.SplitPeople(b.Authors).FirstOrDefault() ?? string.Empty, b.Format, b.WorkId)).ToList())
            .Select(b => b.Id)
            .Where(waiting.Contains)
            .ToList();
    }

    public async Task<BookToLookUp?> GetAsync(Guid bookId, CancellationToken cancellationToken = default)
    {
        var book = await context.Books
            .AsNoTracking()
            .AsSplitQuery()
            .Where(b => b.Id == bookId)
            .Select(b => new
            {
                b.Id,
                b.LibraryId,
                b.Format,
                b.Title,
                b.Isbn,
                b.Asin,
                b.ReleaseDate,
                b.LengthSeconds,
                b.LockedFields,
                HasCover = b.PosterUrl != null,
                Chapters = context.MediaChapters.Count(c => c.MediaItemId == b.Id),
                People = b.Cast.OrderBy(c => c.Order).Select(c => new { c.ActorId, c.Actor.Name, c.Roles, IsComplete = c.Actor.Biography != null && c.Actor.ProfileImageUrl != null }).ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (book == null) return null;

        var authors = book.People.Where(p => p.Roles.HasFlag(MediaCastRole.Author)).ToList();
        var authorIds = authors.Select(a => (Guid?)a.ActorId).ToList();
        var asked = await context.CatalogLinks.AsNoTracking().Where(l => authorIds.Contains(l.ActorId)).Select(l => new { l.ActorId, l.ProviderId }).ToListAsync(cancellationToken);
        return new BookToLookUp
        {
            Id = book.Id,
            LibraryId = book.LibraryId,
            Format = book.Format,
            Title = book.Title,
            Author = authors.FirstOrDefault()?.Name,
            Narrator = book.People.FirstOrDefault(p => p.Roles.HasFlag(MediaCastRole.Narrator))?.Name,
            Isbn = book.Isbn,
            Asin = book.Asin,
            Year = book.ReleaseDate?.Year,
            LengthSeconds = book.LengthSeconds,
            HasCover = book.HasCover,
            IsTitleLocked = book.LockedFields.Contains(nameof(Book.Title), StringComparer.OrdinalIgnoreCase),
            Chapters = book.Chapters,
            Links = await context.CatalogLinks
                .AsNoTracking()
                .Where(l => l.MediaItemId == bookId)
                .Select(l => new KnownCatalogLink(l.ProviderId, l.ExternalId, l.Region, l.Supplied, l.CheckedAt))
                .ToListAsync(cancellationToken),
            Authors = authors.Select(a => new BookAuthorToLookUp(a.ActorId, a.Name, a.IsComplete, asked.Where(l => l.ActorId == a.ActorId).Select(l => l.ProviderId).ToList())).ToList()
        };
    }

    public Task SaveFoundAsync(Guid bookId, string providerId, FoundBook found, bool isChosen, CancellationToken cancellationToken = default) =>
        WithinGateAsync(async () =>
        {
            var book = await context.Books.Include(b => b.Cast).ThenInclude(c => c.Actor).FirstOrDefaultAsync(b => b.Id == bookId, cancellationToken);
            if (book == null) return;

            var links = await context.CatalogLinks.Where(l => l.MediaItemId == bookId).ToListAsync(cancellationToken);
            if (isChosen)
            {
                foreach (var field in links.SelectMany(l => l.Supplied).Distinct().ToList()) await _references.ClearAsync(book, field, cancellationToken);
                context.CatalogLinks.RemoveRange(links);
                links = [];
            }
            var link = links.FirstOrDefault(l => l.ProviderId == providerId) ?? Add(new CatalogLink { MediaItemId = bookId, ProviderId = providerId });
            var isAnotherMatch = link.ExternalId != null && link.ExternalId != found.Book.ProviderId;
            link.ExternalId = found.Book.ProviderId;
            link.Region = found.Book.Region;
            link.PageUrl = found.Book.PageUrl;
            link.Authors = CatalogAuthors.Stored(found.Book.Authors);
            link.CheckedAt = DateTime.UtcNow;

            await ApplyAsync(book, link, found, isChosen, cancellationToken);
            book.LastMetadataRefresh = link.CheckedAt;
            await context.SaveChangesAsync(cancellationToken);
            if (isAnotherMatch && book.WorkLinkSource == BookWorkLinkSource.Provider)
            {
                book.WorkId = (await _references.EnsureWorkAsync(book.Title, BookNames.SplitPeople(book.Authors).FirstOrDefault(), book.Id, cancellationToken)).Id;
                book.WorkLinkSource = BookWorkLinkSource.TitleAndAuthor;
                await context.SaveChangesAsync(cancellationToken);
            }
            await JoinOtherEditionsAsync(book, link, cancellationToken);
        });

    public Task SaveNotFoundAsync(Guid bookId, string providerId, CancellationToken cancellationToken = default) =>
        WithinGateAsync(async () =>
        {
            if (!await context.Books.AnyAsync(b => b.Id == bookId, cancellationToken)) return;
            var link = await context.CatalogLinks.FirstOrDefaultAsync(l => l.MediaItemId == bookId && l.ProviderId == providerId, cancellationToken)
                ?? Add(new CatalogLink { MediaItemId = bookId, ProviderId = providerId });
            link.CheckedAt = DateTime.UtcNow;
            await context.SaveChangesAsync(cancellationToken);
        });

    public Task SaveAuthorAsync(Guid actorId, string providerId, FoundAuthor? found, CancellationToken cancellationToken = default) =>
        WithinGateAsync(async () =>
        {
            var person = await context.Actors.FirstOrDefaultAsync(a => a.Id == actorId, cancellationToken);
            if (person == null || await context.CatalogLinks.AnyAsync(l => l.ActorId == actorId && l.ProviderId == providerId, cancellationToken)) return;

            var link = Add(new CatalogLink { ActorId = actorId, ProviderId = providerId, ExternalId = found?.Author.ProviderId, PageUrl = found?.Author.PageUrl, CheckedAt = DateTime.UtcNow });
            if (person.Biography == null && found?.Author.Biography is { } biography)
            {
                person.Biography = BookReferences.Limit(biography, LongestBiography);
                link.Supplied.Add(BookDetail.Biography);
            }
            if (person.ProfileImageUrl == null && found?.PictureUrl is { } picture)
            {
                person.ProfileImageUrl = picture;
                link.Supplied.Add(BookDetail.Picture);
            }
            await context.SaveChangesAsync(cancellationToken);
        });

    private async Task ApplyAsync(Book book, CatalogLink link, FoundBook found, bool isChosen, CancellationToken cancellationToken)
    {
        var match = found.Book;
        bool Takes(string detail, string lockName, bool isEmpty, bool isOffered)
        {
            if (!isOffered || !isChosen && (book.IsLocked(lockName) || !isEmpty && !link.Supplied.Contains(detail))) return false;
            if (!link.Supplied.Contains(detail)) link.Supplied.Add(detail);
            if (isChosen) book.LockField(lockName);
            return true;
        }

        if (isChosen && Takes(BookDetail.Title, nameof(Book.Title), false, true))
        {
            book.Title = BookReferences.Limit(match.Title, BookReferences.LongestTitle);
            if (!book.IsLocked(nameof(Book.SortTitle))) book.SortTitle = BookNames.SortTitle(book.Title);
        }
        if (Takes(BookDetail.Subtitle, nameof(Book.Subtitle), book.Subtitle == null, match.Subtitle != null && !BookNames.Key(book.Title).Contains(BookNames.Key(match.Subtitle))))
        {
            book.Subtitle = BookReferences.Limited(match.Subtitle, BookReferences.LongestTitle);
        }
        if (Takes(BookDetail.Overview, nameof(Book.Overview), book.Overview == null, match.Description != null)) book.Overview = match.Description;
        if (Takes(BookDetail.Publisher, nameof(Book.Publisher), book.Publisher == null, match.Publisher != null)) book.Publisher = BookReferences.Limited(match.Publisher, LongestPublisher);
        if (Takes(BookDetail.Language, nameof(Book.Language), book.Language == null, found.Language != null)) book.Language = found.Language;
        if (PublishedOn(match) is { } date && Takes(BookDetail.ReleaseDate, nameof(Book.ReleaseDate), book.ReleaseDate == null, true)) book.ReleaseDate = date;
        if (Takes(BookDetail.Cover, nameof(Book.PosterUrl), book.PosterUrl == null, found.CoverUrl != null))
        {
            book.PosterUrl = found.CoverUrl;
            book.OriginalPosterUrl = found.CoverUrl;
        }
        if (match.Series.Count > 0 && Takes(BookDetail.Series, nameof(Book.Series), book.SeriesId == null, true))
        {
            var place = match.Series[0];
            var series = await _references.EnsureSeriesAsync(place.Name, match.Authors.FirstOrDefault()?.Name ?? book.Authors, cancellationToken);
            book.SeriesPosition = decimal.TryParse(place.Position, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var position) && position < 100_000
                ? await _references.NumberInAsync(series, book, book.WorkId, place.Name, Math.Round(position, 2), cancellationToken)
                : null;
            book.SeriesId = series.Id;
        }

        var people = MediaCastRole.None;
        if (Takes(BookDetail.Authors, nameof(Book.Cast), book.Authors == null, match.Authors.Count > 0)) people |= MediaCastRole.Author;
        if (Takes(BookDetail.Narrators, nameof(Book.Cast), book.Narrators == null, match.Narrators.Count > 0 && book.Format == Domain.Enums.BookFormat.Audiobook)) people |= MediaCastRole.Narrator;
        if (people != MediaCastRole.None)
        {
            await _references.SetPeopleAsync(book, match.Authors.Select(a => a.Name).ToList(), match.Narrators.Select(n => n.Name).ToList(), people, cancellationToken);
        }

        if (match.Genres.Count > 0 && Takes(BookDetail.Genres, nameof(Book.GenreNames), !await AnotherCatalogHasGenresAsync(book, link, cancellationToken), true)) book.GenreNames = match.Genres.Take(FileGenres.Most).ToList();
        if (Takes(BookDetail.Rating, nameof(Book.ThirdPartyRating1), book.ThirdPartyRating1 == null, match.Rating is > 0 && (match.RatingCount ?? FewestRatings) >= FewestRatings))
        {
            book.ThirdPartyRating1 = Math.Round((decimal)(match.Rating ?? 0) * 2, 1);
            book.ThirdPartyRating1Name = found.ProviderName;
        }
        if (match.Tags.Count > 0 && (isChosen || book.Keywords is not { Count: > 0 })) book.Keywords = match.Tags.ToList();
        book.PageCount ??= match.PageCount;
        book.Asin = isChosen ? match.Asin ?? book.Asin : book.Asin ?? match.Asin;
        book.Isbn = isChosen ? Isbn(match) ?? book.Isbn : book.Isbn ?? Isbn(match);

        if (found.Chapters is { } chapters && Takes(BookDetail.Chapters, BookDetail.Chapters, true, true)) await ReplaceChaptersAsync(book, chapters, cancellationToken);
    }

    private async Task JoinOtherEditionsAsync(Book book, CatalogLink link, CancellationToken cancellationToken)
    {
        if (book.WorkLinkSource is BookWorkLinkSource.None or BookWorkLinkSource.TitleAndAuthor or BookWorkLinkSource.Provider)
        {
            var others = await context.CatalogLinks
                .Where(l => l.ProviderId == link.ProviderId && l.ExternalId == link.ExternalId && l.MediaItemId != null && l.MediaItemId != book.Id)
                .Join(context.Books.Where(b => b.WorkId != null && b.WorkLinkSource != BookWorkLinkSource.Manual), l => l.MediaItemId, b => b.Id, (_, b) => b)
                .OrderBy(b => b.AddedAt)
                .ThenBy(b => b.Id)
                .Select(b => new { b.WorkId, b.WorkIds, b.Format, b.Title })
                .ToListAsync(cancellationToken);
            var same = others.Where(other => (other.Format != book.Format || BookNames.TitleKey(other.Title) == BookNames.TitleKey(book.Title)) && !WorkIdSources.Differ(WorkIdSources.Goodreads, book.WorkIds ?? [], other.WorkIds ?? [])).Select(other => other.WorkId).ToList();
            if (same.Count > 0 && !same.Contains(book.WorkId) && same[0] is { } workId)
            {
                book.WorkId = workId;
                book.WorkLinkSource = BookWorkLinkSource.Provider;
                await context.SaveChangesAsync(cancellationToken);
            }
        }
        if (book.WorkId is { } work) await _references.ShareSeriesAsync(work, cancellationToken);
    }

    private async Task<bool> AnotherCatalogHasGenresAsync(Book book, CatalogLink link, CancellationToken cancellationToken) =>
        book.GenreNames is { Count: > 0 }
        && await context.CatalogLinks.AnyAsync(l => l.MediaItemId == book.Id && l.Id != link.Id && l.Supplied.Contains(BookDetail.Genres), cancellationToken);

    private async Task ReplaceChaptersAsync(Book book, BookChapterList list, CancellationToken cancellationToken)
    {
        var end = book.LengthSeconds ?? list.Duration.TotalSeconds;
        var chapters = list.Chapters.Where(c => c.Start.TotalSeconds < end).ToList();
        context.MediaChapters.RemoveRange(await context.MediaChapters.Where(c => c.MediaItemId == book.Id).ToListAsync(cancellationToken));
        context.MediaChapters.AddRange(chapters.Select((chapter, i) => new MediaItemChapter
        {
            MediaItemId = book.Id,
            Position = i,
            Title = BookReferences.Limit(chapter.Title, BookReferences.LongestTitle),
            StartSeconds = chapter.Start.TotalSeconds,
            EndSeconds = i + 1 < chapters.Count ? chapters[i + 1].Start.TotalSeconds : end,
            Source = ChapterSource.Provider
        }));
    }

    private CatalogLink Add(CatalogLink link)
    {
        context.CatalogLinks.Add(link);
        return link;
    }

    private Task WithinGateAsync(Func<Task> save) =>
        gate.RunAsync(async () =>
        {
            context.ChangeTracker.Clear();
            try
            {
                await save();
            }
            finally
            {
                context.ChangeTracker.Clear();
            }
        });

    private static string? Isbn(BookMetadata match) => match.Isbns.FirstOrDefault(i => i.Length == 13) ?? match.Isbns.FirstOrDefault(i => i.Length == 10);

    private static DateOnly? PublishedOn(BookMetadata match) =>
        match.PublishedOn ?? ((match.PublishedYear ?? match.FirstPublishedYear) is > 0 and < 3000 and { } year ? new DateOnly(year, 1, 1) : null);
}

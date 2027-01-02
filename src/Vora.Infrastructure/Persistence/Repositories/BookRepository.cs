using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vora.Application.Artwork.Collages;
using Vora.Application.Artwork.Drawn;
using Vora.Application.Books;
using Vora.Application.Books.Details;
using Vora.Application.Books.Joining;
using Vora.Application.Books.Scanning;
using Vora.Application.Books.ViewModels;
using Vora.Application.Media;
using Vora.Application.Search;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class BookRepository(VoraDbContext context, ICatalogCredits credits) : IBookRepository
{
    private readonly SpoilerGuard spoilers = new(context);

    public async Task<BookPageVM> ListAsync(BookListQuery query, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var shelf = Openable(access);
        if (query.LibraryId is { } libraryId) shelf = shelf.Where(b => b.LibraryId == libraryId);
        if (query.Format is { } format) shelf = shelf.Where(b => b.Format == format);
        if (query.PersonId is { } personId) shelf = shelf.Where(b => b.Cast.Any(c => c.ActorId == personId));
        if (query.SeriesId is { } seriesId) shelf = shelf.Where(b => b.SeriesId == seriesId);
        if (query.FavoritesOnly) shelf = shelf.Where(b => context.ProfileFavorites.Any(f => f.ProfileId == profileId && f.MediaItemId == b.Id));
        if (query.UnmatchedOnly) shelf = shelf.Where(b => !context.CatalogLinks.Any(l => l.MediaItemId == b.Id && l.ExternalId != null && l.ProviderId != WorkIdSources.WikidataPlugin));

        var books = OnePerWork(shelf);
        books = Matching(books, query.Search);

        var states = context.UserReadingStates.Where(s => s.ProfileId == profileId);
        books = query.Status switch
        {
            ReadingStatus.Finished => books.Where(b => states.Any(s => s.MediaItemId == b.Id && s.IsFinished)),
            ReadingStatus.InProgress => books.Where(b => states.Any(s => s.MediaItemId == b.Id && !s.IsFinished && (s.PositionSeconds > 0 || s.Progress > 0))),
            ReadingStatus.NotStarted => books.Where(b => !states.Any(s => s.MediaItemId == b.Id && (s.IsFinished || s.PositionSeconds > 0 || s.Progress > 0))),
            _ => books
        };

        var page = new BookPageVM
        {
            Total = await books.CountAsync(cancellationToken),
            Items = await Sorted(books, query, profileId)
                .Skip(Math.Max(0, query.Skip))
                .Take(Math.Clamp(query.Take, 1, BookListQuery.LargestPage))
                .Select(ListItem(profileId))
                .ToListAsync(cancellationToken)
        };
        await spoilers.HideAsync(profileId, page.Items, cancellationToken);
        return page;
    }

    public async Task<List<BookListItemVM>> SearchAsync(string text, BookFormat format, Guid? profileId, MediaAccessFilter access, int limit, CancellationToken cancellationToken = default)
    {
        var shelf = OfFormat(Openable(access), format);
        var isbn = BookIdentifiers.Isbn13(text);
        var asin = BookIdentifiers.Asin(text);
        if (isbn != null || asin != null)
        {
            var numbered = await shelf
                .Where(b => (isbn != null && b.Isbn == isbn) || (asin != null && b.Asin == asin))
                .OrderBy(b => b.SortTitle ?? b.Title)
                .ThenBy(b => b.Id)
                .Take(limit)
                .Select(ListItem(profileId))
                .ToListAsync(cancellationToken);
            if (numbered.Count > 0) return await GuardedAsync(numbered);
        }

        var start = LikePattern.StartingWith(text.Trim());
        var phrase = LikePattern.Containing(text.Trim());
        var exactly = LikePattern.Exactly(text.Trim());
        var position = BookSearchTerms.From(text)?.Position;
        return await GuardedAsync(await Matching(OnePerWork(shelf), text)
            .OrderBy(b => EF.Functions.ILike(b.Title, exactly) ? 0 : position != null && b.SeriesPosition == position ? 1 : EF.Functions.ILike(b.Title, start) ? 2 : EF.Functions.ILike(b.Title, phrase) ? 3 : 4)
            .ThenBy(b => b.Series == null ? null : b.Series.Name)
            .ThenBy(b => b.SeriesPosition)
            .ThenBy(b => b.SortTitle ?? b.Title)
            .ThenBy(b => b.Id)
            .Take(limit)
            .Select(ListItem(profileId))
            .ToListAsync(cancellationToken));

        async Task<List<BookListItemVM>> GuardedAsync(List<BookListItemVM> found)
        {
            await spoilers.HideAsync(profileId, found, cancellationToken);
            return found;
        }
    }

    private static IQueryable<Book> Matching(IQueryable<Book> books, string? text)
    {
        var terms = BookSearchTerms.From(text);
        if (terms != null)
        {
            var number = LikePattern.Containing(terms.Number);
            books = books.Where(b => b.SeriesPosition == terms.Position
                || EF.Functions.ILike(b.Title, number)
                || (b.Series != null && EF.Functions.ILike(b.Series.Name, number)));
        }

        foreach (var pattern in LikePattern.Words(terms?.Name ?? text))
        {
            books = books.Where(b => EF.Functions.ILike(b.Title, pattern)
                || (b.Authors != null && EF.Functions.ILike(b.Authors, pattern))
                || (b.Narrators != null && EF.Functions.ILike(b.Narrators, pattern))
                || (b.Series != null && (EF.Functions.ILike(b.Series.Name, pattern) || b.Series.OtherNames.Any(n => EF.Functions.ILike(n.Name, pattern)))));
        }
        return books;
    }

    public async Task<List<BookListItemVM>> GetItemsAsync(IReadOnlyCollection<Guid> bookIds, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var items = await Openable(access).Where(b => bookIds.Contains(b.Id)).Select(ListItem(profileId)).ToListAsync(cancellationToken);
        await spoilers.HideAsync(profileId, items, cancellationToken);
        return items;
    }

    public async Task<BookDetailsVM?> GetDetailsAsync(Guid bookId, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var item = await Openable(access).Where(b => b.Id == bookId).Select(ListItem(profileId)).FirstOrDefaultAsync(cancellationToken);
        if (item == null) return null;

        var extra = await context.Books
            .AsNoTracking()
            .Where(b => b.Id == bookId)
            .Select(b => new { b.Overview, b.Publisher, b.GenreNames, b.ThirdPartyRating1, b.ThirdPartyRating1Name, b.Language, b.Isbn, b.Asin, b.IsAbridged, b.IsProtected, Files = b.MediaParts.OrderBy(p => p.PartNumber).Select(p => p.Container).ToList(), b.WorkId, Rating = b.ContentRating ?? b.Library.DefaultAgeRating, b.ServerAdminRating, MyRating = context.UserMediaRatings.Where(r => r.ProfileId == profileId && r.MediaItemId == b.Id).Select(r => (decimal?)r.Rating).FirstOrDefault() })
            .FirstAsync(cancellationToken);
        var state = profileId == null
            ? null
            : await context.UserReadingStates.AsNoTracking().FirstOrDefaultAsync(s => s.ProfileId == profileId && s.MediaItemId == bookId, cancellationToken);

        var details = new BookDetailsVM
        {
            Id = item.Id,
            LibraryId = item.LibraryId,
            Format = item.Format,
            Title = item.Title,
            Subtitle = item.Subtitle,
            CoverUrl = item.CoverUrl,
            Authors = item.Authors,
            Narrators = item.Narrators,
            SeriesId = item.SeriesId,
            SeriesName = item.SeriesName,
            SeriesPosition = item.SeriesPosition,
            Year = item.Year,
            LengthSeconds = item.LengthSeconds,
            Editions = item.Editions,
            PositionSeconds = item.PositionSeconds,
            Progress = item.Progress,
            IsFinished = item.IsFinished,
            AddedAt = item.AddedAt,
            Overview = extra.Overview,
            Publisher = extra.Publisher,
            Genres = extra.GenreNames ?? [],
            Rating = extra.ThirdPartyRating1,
            RatingSource = extra.ThirdPartyRating1Name,
            Credits = credits.For(await context.CatalogLinks
                .AsNoTracking()
                .Where(l => l.MediaItemId == bookId && l.Supplied.Count > 0)
                .OrderBy(l => l.ProviderId)
                .Select(l => new CreditedSource(l.ProviderId, l.PageUrl, l.TextSources))
                .ToListAsync(cancellationToken)),
            Language = extra.Language,
            Isbn = extra.Isbn,
            Asin = extra.Asin,
            AgeRating = extra.Rating,
            MyRating = extra.MyRating,
            ServerAdminRating = extra.ServerAdminRating,
            IsAbridged = extra.IsAbridged,
            IsProtected = extra.IsProtected,
            FileFormats = item.Format == BookFormat.EBook ? extra.Files.OfType<string>().Distinct().ToList() : [],
            OpensAsPages = item.Format == BookFormat.EBook && extra.Files.FirstOrDefault() == EbookFormats.Pdf,
            State = ListeningRules.Describe(bookId, state),
            People = await context.MediaCastMembers
                .AsNoTracking()
                .Where(c => c.MediaItemId == bookId)
                .OrderBy(c => c.Order)
                .Select(c => new BookPersonVM
                {
                    Id = c.ActorId,
                    Name = c.Actor.Name,
                    ImageUrl = c.Actor.ProfileImageUrl,
                    IsAuthor = (c.Roles & MediaCastRole.Author) != 0,
                    IsNarrator = (c.Roles & MediaCastRole.Narrator) != 0
                })
                .ToListAsync(cancellationToken),
            Chapters = await context.MediaChapters
                .AsNoTracking()
                .Where(c => c.MediaItemId == bookId)
                .OrderBy(c => c.Position)
                .Select(c => new BookChapterVM { Index = c.Position, Title = c.Title, StartSeconds = c.StartSeconds, EndSeconds = c.EndSeconds })
                .ToListAsync(cancellationToken),
            OtherEditions = extra.WorkId == null ? [] : await Openable(access)
                .Where(b => b.WorkId == extra.WorkId && b.Id != bookId)
                .OrderBy(b => b.AddedAt)
                .Select(b => new BookEditionVM
                {
                    Id = b.Id,
                    Format = b.Format,
                    Title = b.Title,
                    Narrators = b.Narrators,
                    CoverUrl = b.PosterUrl ?? DrawnCoverAddress.For(b.Id, b.Title),
                    LengthSeconds = b.LengthSeconds ?? 0,
                    IsAbridged = b.IsAbridged,
                    Progress = context.UserReadingStates.Where(s => s.ProfileId == profileId && s.MediaItemId == b.Id).Select(s => s.Progress).FirstOrDefault(),
                    LastListenedAt = context.UserReadingStates.Where(s => s.ProfileId == profileId && s.MediaItemId == b.Id).Select(s => s.LastReadAt).FirstOrDefault()
                })
                .ToListAsync(cancellationToken)
        };
        await spoilers.HideAsync(profileId, [details], cancellationToken);
        await spoilers.HideAsync(profileId, details.OtherEditions, cancellationToken);
        return details;
    }

    public async Task<List<BookSeriesVM>> ListSeriesAsync(Guid? libraryId, BookFormat? format, Guid? profileId, MediaAccessFilter access, Guid? favoritesOf = null, CancellationToken cancellationToken = default)
    {
        var rows = await OnePerWork(OfFormat(InLibrary(Openable(access), libraryId), format))
            .Where(b => b.SeriesId != null && (favoritesOf == null || context.ProfileFavorites.Any(f => f.ProfileId == favoritesOf && f.BookSeriesId == b.SeriesId)))
            .Select(b => new { b.Id, b.SeriesId, Name = b.Series == null ? string.Empty : b.Series.Name, b.SeriesPosition, b.Title, b.PosterUrl, b.Authors })
            .ToListAsync(cancellationToken);
        var hidden = await spoilers.FindHiddenAsync(profileId, rows.ConvertAll(r => r.Id), cancellationToken);

        return rows
            .GroupBy(r => r.SeriesId)
            .Select(g =>
            {
                var first = g.OrderBy(r => r.SeriesPosition == null).ThenBy(r => r.SeriesPosition).ThenBy(r => r.Title).ToList();
                return new BookSeriesVM
                {
                    Id = g.Key ?? Guid.Empty,
                    Name = first[0].Name,
                    CoverUrl = CoverCollageAddress.For(first.Where(r => r.PosterUrl != null && !hidden.Contains(r.Id)).Select(r => new CollageCover(r.Id, r.PosterUrl ?? string.Empty))) ?? DrawnCoverAddress.For(first[0].Id, first[0].Title),
                    Authors = first[0].Authors,
                    Books = first.Count
                };
            })
            .OrderBy(s => BookNames.SortTitle(s.Name), StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<List<BookPersonVM>> ListPeopleAsync(Guid? libraryId, BookPersonRole role, BookFormat? format, MediaAccessFilter access, Guid? favoritesOf = null, CancellationToken cancellationToken = default)
    {
        var wanted = role == BookPersonRole.Author ? MediaCastRole.Author : MediaCastRole.Narrator;
        var books = OnePerWork(OfFormat(InLibrary(Openable(access), libraryId), format), everyNarration: role == BookPersonRole.Narrator).Select(b => b.Id);
        var people = await context.MediaCastMembers
            .AsNoTracking()
            .Where(c => (c.Roles & wanted) != 0 && books.Contains(c.MediaItemId))
            .Where(c => favoritesOf == null || context.ProfileFavorites.Any(f => f.ProfileId == favoritesOf && f.ActorId == c.ActorId))
            .GroupBy(c => new { c.ActorId, c.Actor.Name, c.Actor.ProfileImageUrl })
            .Select(g => new BookPersonVM { Id = g.Key.ActorId, Name = g.Key.Name, ImageUrl = g.Key.ProfileImageUrl, Books = g.Count() })
            .ToListAsync(cancellationToken);

        foreach (var person in people)
        {
            person.IsAuthor = role == BookPersonRole.Author;
            person.IsNarrator = role == BookPersonRole.Narrator;
        }
        return people.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public async Task<BookPersonDetailsVM?> GetPersonAsync(Guid personId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var books = Openable(access).Select(b => b.Id);
        var roles = await context.MediaCastMembers.AsNoTracking().Where(c => c.ActorId == personId && books.Contains(c.MediaItemId)).Select(c => c.Roles).ToListAsync(cancellationToken);
        if (roles.Count == 0) return null;

        var person = await context.Actors.AsNoTracking().Where(a => a.Id == personId).Select(a => new { a.Name, a.ProfileImageUrl, a.Biography }).FirstAsync(cancellationToken);
        return new BookPersonDetailsVM
        {
            Id = personId,
            Name = person.Name,
            ImageUrl = person.ProfileImageUrl,
            Biography = person.Biography,
            OtherNames = await context.PersonNames.AsNoTracking().Where(n => n.ActorId == personId).OrderBy(n => n.Name).Select(n => n.Name).ToListAsync(cancellationToken),
            IsAuthor = roles.Any(r => r.HasFlag(MediaCastRole.Author)),
            IsNarrator = roles.Any(r => r.HasFlag(MediaCastRole.Narrator)),
            Books = roles.Count,
            Credits = credits.For(await context.CatalogLinks
                .AsNoTracking()
                .Where(l => l.ActorId == personId && l.Supplied.Count > 0)
                .OrderBy(l => l.ProviderId)
                .Select(l => new CreditedSource(l.ProviderId, l.PageUrl, l.TextSources))
                .ToListAsync(cancellationToken))
        };
    }

    public async Task<List<ContinueListeningBookVM>> GetUnfinishedAsync(Guid profileId, MediaAccessFilter access, int limit, CancellationToken cancellationToken = default)
    {
        var books = Openable(access).Where(b => b.Format == BookFormat.Audiobook);
        var rows = await context.UserReadingStates
            .AsNoTracking()
            .Where(s => s.ProfileId == profileId && !s.IsFinished && !s.IsHiddenFromContinue && (s.PositionSeconds >= ListeningRules.MinimumSeconds || (s.PositionSeconds == null && s.StartedAt != null)) && s.LastReadAt != null)
            .Join(books, s => s.MediaItemId, b => b.Id, (s, b) => new { State = s, Book = b })
            .OrderByDescending(r => r.State.LastReadAt)
            .Take(limit)
            .Select(r => new ContinueListeningBookVM
            {
                Id = r.Book.Id,
                Title = r.Book.Title,
                CoverUrl = r.Book.PosterUrl ?? DrawnCoverAddress.For(r.Book.Id, r.Book.Title),
                Authors = r.Book.Authors,
                Narrators = r.Book.Narrators,
                ChapterTitle = context.MediaChapters
                    .Where(c => c.MediaItemId == r.Book.Id && c.StartSeconds <= r.State.PositionSeconds)
                    .OrderByDescending(c => c.Position)
                    .Select(c => c.Title)
                    .FirstOrDefault(),
                PositionSeconds = r.State.PositionSeconds ?? 0,
                LengthSeconds = r.Book.LengthSeconds ?? 0,
                Progress = r.State.Progress,
                LastListenedAt = r.State.LastReadAt ?? DateTime.MinValue
            })
            .ToListAsync(cancellationToken);

        foreach (var row in rows) row.SecondsLeft = Math.Max(0, row.LengthSeconds - row.PositionSeconds);
        return rows;
    }

    public Task<List<ContinueReadingBookVM>> GetUnreadAsync(Guid profileId, MediaAccessFilter access, int limit, CancellationToken cancellationToken = default) =>
        context.UserReadingStates
            .AsNoTracking()
            .Where(s => s.ProfileId == profileId && !s.IsFinished && !s.IsHiddenFromContinue && (s.Locator != null || s.StartedAt != null) && s.LastReadAt != null)
            .Join(Openable(access).Where(b => b.Format == BookFormat.EBook), s => s.MediaItemId, b => b.Id, (s, b) => new { State = s, Book = b })
            .OrderByDescending(r => r.State.LastReadAt)
            .Take(limit)
            .Select(r => new ContinueReadingBookVM
            {
                Id = r.Book.Id,
                Title = r.Book.Title,
                CoverUrl = r.Book.PosterUrl ?? DrawnCoverAddress.For(r.Book.Id, r.Book.Title),
                Authors = r.Book.Authors,
                SeriesName = r.Book.Series == null ? null : r.Book.Series.Name,
                SeriesPosition = r.Book.SeriesPosition,
                Progress = r.State.Progress,
                LastReadAt = r.State.LastReadAt ?? DateTime.MinValue
            })
            .ToListAsync(cancellationToken);

    public async Task<List<Guid>?> GetIdsToMarkAsync(Guid profileId, Guid seriesId, bool finished, BookFormat? format, Guid? throughBookId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var inSeries = Openable(access).Where(b => b.SeriesId == seriesId);
        if (!await inSeries.AnyAsync(cancellationToken)) return null;

        if (throughBookId is { } lastId)
        {
            var last = await inSeries.Where(b => b.Id == lastId).Select(b => new { b.Format, b.SeriesPosition }).FirstOrDefaultAsync(cancellationToken);
            if (last == null) return null;
            format = last.Format;
            inSeries = inSeries.Where(b => b.Id == lastId || b.SeriesPosition <= last.SeriesPosition);
        }
        if (format != null) inSeries = inSeries.Where(b => b.Format == format);

        return await inSeries
            .Where(b => context.UserReadingStates.Any(s => s.ProfileId == profileId && s.MediaItemId == b.Id && s.IsFinished) != finished)
            .OrderBy(b => b.SeriesPosition)
            .ThenBy(b => b.Id)
            .Select(b => b.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<BookFacts?> GetFactsAsync(Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var book = await Openable(access)
            .Where(b => b.Id == bookId)
            .Select(b => new
            {
                b.WorkId,
                b.LengthSeconds,
                b.Format,
                b.IsProtected,
                Last = context.MediaChapters.Where(c => c.MediaItemId == b.Id).OrderByDescending(c => c.Position).Select(c => new { c.Title, c.StartSeconds }).FirstOrDefault()
            })
            .FirstOrDefaultAsync(cancellationToken);
        return book == null
            ? null
            : new BookFacts(bookId, book.WorkId, book.LengthSeconds ?? 0, book.Last != null && ListeningRules.IsCredits(book.Last.Title) ? book.Last.StartSeconds : null, book.Format, book.IsProtected);
    }

    public async Task<List<BookFile>> GetFilesAsync(Guid bookId, CancellationToken cancellationToken = default)
    {
        var parts = await context.Books
            .AsNoTracking()
            .Where(b => b.Id == bookId)
            .SelectMany(b => b.MediaParts)
            .OrderBy(p => p.PartNumber)
            .Select(p => new { p.Id, p.FilePath, p.Duration, Codec = p.AudioTracks.OrderBy(t => t.Id).Select(t => t.Codec).FirstOrDefault() })
            .ToListAsync(cancellationToken);
        return parts.Select(p => new BookFile(p.FilePath, p.Duration?.TotalSeconds ?? 0, p.Codec, p.Id)).ToList();
    }

    public async Task<ReadingHistoryPageVM> GetHistoryAsync(Guid profileId, BookFormat? format, MediaAccessFilter access, int skip, int take, CancellationToken cancellationToken = default)
    {
        var rows = context.ReadingHistory
            .AsNoTracking()
            .Where(h => h.ProfileId == profileId)
            .Join(OfFormat(Openable(access), format), h => h.MediaItemId, b => b.Id, (h, b) => new { Entry = h, Book = b });

        return new ReadingHistoryPageVM
        {
            Total = await rows.CountAsync(cancellationToken),
            Items = await rows
                .OrderByDescending(r => r.Entry.LastReadAt)
                .ThenBy(r => r.Entry.Id)
                .Skip(skip)
                .Take(take)
                .Select(r => new ReadingHistoryVM
                {
                    Id = r.Entry.Id,
                    BookId = r.Book.Id,
                    Format = r.Book.Format,
                    Title = r.Book.Title,
                    Authors = r.Book.Authors,
                    CoverUrl = r.Book.PosterUrl ?? DrawnCoverAddress.For(r.Book.Id, r.Book.Title),
                    StartedAt = r.Entry.StartedAt,
                    LastListenedAt = r.Entry.LastReadAt,
                    FinishedAt = r.Entry.FinishedAt,
                    Progress = r.Entry.Progress,
                    DeviceName = r.Entry.DeviceName
                })
                .ToListAsync(cancellationToken)
        };
    }

    private IQueryable<Book> Openable(MediaAccessFilter access) =>
        context.MediaItems.AsNoTracking().Where(MediaAccessRules.Openable(access)).OfType<Book>();

    private static IQueryable<Book> InLibrary(IQueryable<Book> books, Guid? libraryId) =>
        libraryId is { } id ? books.Where(b => b.LibraryId == id) : books;

    private static IQueryable<Book> OfFormat(IQueryable<Book> books, BookFormat? format) =>
        format is { } wanted ? books.Where(b => b.Format == wanted) : books;

    private static IQueryable<Book> OnePerWork(IQueryable<Book> shelf, bool everyNarration = false) =>
        everyNarration
            ? shelf
            : shelf.Where(b => b.WorkId == null || !shelf.Any(o => o.WorkId == b.WorkId && o.Format == b.Format && (o.AddedAt < b.AddedAt || (o.AddedAt == b.AddedAt && o.Id.CompareTo(b.Id) < 0))));

    private IOrderedQueryable<Book> Sorted(IQueryable<Book> books, BookListQuery query, Guid? profileId)
    {
        var down = query.Descending;
        var ordered = query.Sort switch
        {
            BookSort.Author => By(books, b => b.Authors ?? string.Empty, down),
            BookSort.Series => By(books.OrderBy(b => b.SeriesId == null), b => b.Series == null ? string.Empty : b.Series.Name, down).ThenBy(b => b.SeriesPosition == null).ThenBy(b => b.SeriesPosition),
            BookSort.Released => By(books.OrderBy(b => b.ReleaseDate == null), b => b.ReleaseDate, down),
            BookSort.RecentlyAdded => By(books, b => b.AddedAt, !down),
            BookSort.RecentlyListened => By(books, b => context.UserReadingStates.Where(s => s.ProfileId == profileId && s.MediaItemId == b.Id).Select(s => s.LastReadAt).FirstOrDefault() ?? DateTime.MinValue, !down),
            BookSort.Length => By(books, b => b.LengthSeconds ?? 0, down),
            _ => By(books, b => b.SortTitle ?? b.Title, down)
        };
        return ordered.ThenBy(b => b.SortTitle ?? b.Title).ThenBy(b => b.Id);
    }

    private static IOrderedQueryable<Book> By<TKey>(IQueryable<Book> books, Expression<Func<Book, TKey>> key, bool descending) =>
        descending ? books.OrderByDescending(key) : books.OrderBy(key);

    private static IOrderedQueryable<Book> By<TKey>(IOrderedQueryable<Book> books, Expression<Func<Book, TKey>> key, bool descending) =>
        descending ? books.ThenByDescending(key) : books.ThenBy(key);

    private Expression<Func<Book, BookListItemVM>> ListItem(Guid? profileId) => b => new BookListItemVM
    {
        Id = b.Id,
        LibraryId = b.LibraryId,
        Format = b.Format,
        Title = b.Title,
        Subtitle = b.Subtitle,
        CoverUrl = b.PosterUrl ?? DrawnCoverAddress.For(b.Id, b.Title),
        Authors = b.Authors,
        Narrators = b.Narrators,
        SeriesId = b.SeriesId,
        SeriesName = b.Series == null ? null : b.Series.Name,
        SeriesPosition = b.SeriesPosition,
        Year = b.ReleaseDate == null ? null : b.ReleaseDate.Value.Year,
        LengthSeconds = b.LengthSeconds ?? 0,
        Editions = b.WorkId == null ? 1 : context.Books.Count(o => o.WorkId != null && o.WorkId == b.WorkId && o.Format == b.Format && o.MissingSince == null),
        PositionSeconds = context.UserReadingStates.Where(s => s.ProfileId == profileId && s.MediaItemId == b.Id).Select(s => s.PositionSeconds).FirstOrDefault() ?? 0,
        Progress = context.UserReadingStates.Where(s => s.ProfileId == profileId && s.MediaItemId == b.Id).Select(s => s.Progress).FirstOrDefault(),
        IsFinished = context.UserReadingStates.Any(s => s.ProfileId == profileId && s.MediaItemId == b.Id && s.IsFinished),
        IsProtected = b.IsProtected,
        AddedAt = b.AddedAt
    };
}

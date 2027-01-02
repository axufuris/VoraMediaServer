using Microsoft.EntityFrameworkCore;
using Vora.Application.Books;
using Vora.Application.Books.Details;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

internal sealed class BookReferences(VoraDbContext context)
{
    public const int LongestTitle = 500;

    public async Task<BookSeries> EnsureSeriesAsync(string name, string? author, CancellationToken cancellationToken)
    {
        var key = BookNames.SeriesKey(name, author);
        var renamed = await context.BookSeriesNames.Where(n => n.MatchKey == key).Select(n => n.BookSeries).FirstOrDefaultAsync(cancellationToken);
        if (renamed != null) return renamed;
        if (await SeriesOfTheSameAuthorAsync(name, author, cancellationToken) is { } shared) return shared;
        if (await context.BookSeries.FirstOrDefaultAsync(s => s.MatchKey == key, cancellationToken) is { } known) return known;

        var series = new BookSeries { Name = Limit(name, LongestTitle), MatchKey = key };
        context.BookSeries.Add(series);
        await context.SaveChangesAsync(cancellationToken);
        return series;
    }

    public async Task<decimal?> NumberInAsync(BookSeries series, Book book, Guid? workId, string givenName, decimal number, CancellationToken cancellationToken)
    {
        if (BookNames.TitleKey(givenName) == BookNames.TitleKey(series.Name)) return number;

        var others = await context.Books.AsNoTracking()
            .Where(b => b.SeriesId == series.Id && b.Id != book.Id && b.SeriesPosition != null && (b.SeriesPosition == number || (b.WorkId != null && b.WorkId == workId)))
            .OrderBy(b => b.AddedAt)
            .ThenBy(b => b.Id)
            .Select(b => new { b.WorkId, b.SeriesPosition })
            .ToListAsync(cancellationToken);
        if (others.FirstOrDefault(b => b.WorkId != null && b.WorkId == workId) is { } sameWork) return sameWork.SeriesPosition;
        var lostItsNumber = book.SeriesId == series.Id && book.SeriesPosition == null;
        return lostItsNumber && others.Count > 0 ? null : number;
    }

    public async Task<BookWork> EnsureWorkAsync(string title, string? author, Guid? bookId, CancellationToken cancellationToken)
    {
        if (await WorkOfTheSameTitleAsync(title, author, bookId, cancellationToken) is { } shared) return shared;

        var key = BookNames.WorkKey(title, author);
        if (await context.BookWorks.FirstOrDefaultAsync(w => w.MatchKey == key, cancellationToken) is { } known) return known;

        var work = new BookWork { Title = Limit(title, LongestTitle), MatchKey = key };
        context.BookWorks.Add(work);
        await context.SaveChangesAsync(cancellationToken);
        return work;
    }

    public async Task ShareSeriesAsync(Guid workId, CancellationToken cancellationToken)
    {
        var editions = await context.Books.Where(b => b.WorkId == workId).OrderBy(b => b.AddedAt).ThenBy(b => b.Id).ToListAsync(cancellationToken);
        var ids = editions.Select(b => (Guid?)b.Id).ToList();
        var supplied = await context.CatalogLinks.Where(l => ids.Contains(l.MediaItemId) && l.Supplied.Contains(BookDetail.Series)).Select(l => l.MediaItemId).ToListAsync(cancellationToken);
        if (editions.Where(b => b.SeriesId != null && (b.IsSeriesFromFile || b.IsLocked(nameof(Book.Series)) || supplied.Contains(b.Id))).MaxBy(b => b.SeriesPosition != null) is not { } known) return;

        foreach (var book in editions.Where(b => b.SeriesPosition == null && (b.SeriesId == null || b.SeriesId == known.SeriesId) && !b.IsLocked(nameof(Book.Series))))
        {
            (book.SeriesId, book.SeriesPosition) = (known.SeriesId, known.SeriesPosition);
        }
        await context.SaveChangesAsync(cancellationToken);
    }

    private async Task<BookWork?> WorkOfTheSameTitleAsync(string title, string? author, Guid? bookId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(author)) return null;
        var name = LikePattern.Exactly(BookNames.WithoutEdition(title));
        string[] patterns = [name, $"{name} (%edition)", $"{name} [%edition]"];
        var editions = await context.Books
            .AsNoTracking()
            .Where(b => b.Id != bookId && patterns.Any(pattern => EF.Functions.ILike(b.Title, pattern)) && b.WorkId != null && b.WorkLinkSource != BookWorkLinkSource.Manual && b.Authors != null)
            .OrderBy(b => b.AddedAt)
            .ThenBy(b => b.Id)
            .Select(b => new { b.Work, b.Authors })
            .ToListAsync(cancellationToken);
        return editions.Find(b => IsBySamePerson(author, b.Authors))?.Work is { } work ? await context.BookWorks.FindAsync([work.Id], cancellationToken) : null;
    }

    private async Task<BookSeries?> SeriesOfTheSameAuthorAsync(string name, string? author, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(author)) return null;
        var pattern = LikePattern.Exactly(name);
        var known = await context.BookSeries
            .Where(s => EF.Functions.ILike(s.Name, pattern))
            .Select(s => new { Series = s, First = s.Books.OrderBy(b => b.AddedAt).ThenBy(b => b.Id).Select(b => new { b.AddedAt, b.Authors }).FirstOrDefault() })
            .ToListAsync(cancellationToken);
        return known.Where(s => s.First != null && IsBySamePerson(author, s.First.Authors)).MinBy(s => s.First?.AddedAt)?.Series;
    }

    private static bool IsBySamePerson(string author, string? authors) =>
        BookNames.SplitPeople(authors).FirstOrDefault() is { } first && (BookNames.Key(first) == BookNames.Key(author) || BookNames.IsSamePerson(first, author));

    public async Task SetPeopleAsync(Book book, IReadOnlyList<string> authors, IReadOnlyList<string> narrators, MediaCastRole replaced, CancellationToken cancellationToken)
    {
        var wanted = new Dictionary<Guid, MediaCastMember>();
        var order = 0;
        var credits = authors.Select(n => (Name: n, Role: MediaCastRole.Author)).Concat(narrators.Select(n => (Name: n, Role: MediaCastRole.Narrator))).Where(c => replaced.HasFlag(c.Role)).ToList();
        var people = await KnownPeople.EnsureAsync(context, credits.Select(c => c.Name), r => r.MediaItem is Book, cancellationToken);
        foreach (var (name, role) in credits)
        {
            var person = people[KnownPeople.KeyOf(name)];
            if (wanted.TryGetValue(person.Id, out var known)) known.Roles |= role;
            else wanted[person.Id] = new MediaCastMember { ActorId = person.Id, MediaItemId = book.Id, Roles = role, Order = order++ };
        }

        foreach (var member in book.Cast.ToList())
        {
            if (wanted.Remove(member.ActorId, out var match))
            {
                member.Roles = (member.Roles & ~replaced) | match.Roles;
                member.Order = match.Order;
            }
            else if ((member.Roles & ~replaced) == 0)
            {
                book.Cast.Remove(member);
            }
            else
            {
                member.Roles &= ~replaced;
            }
        }
        foreach (var member in wanted.Values) book.Cast.Add(member);

        if (replaced.HasFlag(MediaCastRole.Author)) book.Authors = KnownPeople.Credited(authors, people);
        if (replaced.HasFlag(MediaCastRole.Narrator)) book.Narrators = KnownPeople.Credited(narrators, people);
    }

    public async Task ClearAsync(Book book, string detail, CancellationToken cancellationToken)
    {
        switch (detail)
        {
            case BookDetail.Subtitle: book.Subtitle = null; break;
            case BookDetail.Overview: book.Overview = null; break;
            case BookDetail.Publisher: book.Publisher = null; break;
            case BookDetail.Language: book.Language = null; break;
            case BookDetail.ReleaseDate: book.ReleaseDate = null; break;
            case BookDetail.Cover: book.PosterUrl = book.OriginalPosterUrl = null; break;
            case BookDetail.Genres: book.GenreNames = null; break;
            case BookDetail.Rating: (book.ThirdPartyRating1, book.ThirdPartyRating1Name) = (null, null); break;
            case BookDetail.Series: (book.SeriesId, book.SeriesPosition, book.IsSeriesFromFile) = (null, null, false); break;
            case BookDetail.Authors: await SetPeopleAsync(book, [], [], MediaCastRole.Author, cancellationToken); break;
            case BookDetail.Narrators: await SetPeopleAsync(book, [], [], MediaCastRole.Narrator, cancellationToken); break;
        }
    }

    public static string? Limited(string? text, int length) => text == null ? null : Limit(text, length);

    public static string Limit(string text, int length) => text.Length > length ? text[..length] : text;
}

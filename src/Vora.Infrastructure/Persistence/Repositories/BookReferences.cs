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
    private const int LongestPeople = 1000;

    public async Task<BookSeries> EnsureSeriesAsync(string name, string? author, CancellationToken cancellationToken)
    {
        var key = BookNames.SeriesKey(name, author);
        if (await context.BookSeries.FirstOrDefaultAsync(s => s.MatchKey == key, cancellationToken) is { } known) return known;

        var series = new BookSeries { Name = Limit(name, LongestTitle), MatchKey = key };
        context.BookSeries.Add(series);
        await context.SaveChangesAsync(cancellationToken);
        return series;
    }

    public async Task SetPeopleAsync(Book book, IReadOnlyList<string> authors, IReadOnlyList<string> narrators, MediaCastRole replaced, CancellationToken cancellationToken)
    {
        var wanted = new Dictionary<Guid, MediaCastMember>();
        var order = 0;
        foreach (var (name, role) in authors.Select(n => (n, MediaCastRole.Author)).Concat(narrators.Select(n => (n, MediaCastRole.Narrator))).Where(p => replaced.HasFlag(p.Item2)))
        {
            var person = await EnsurePersonAsync(name, cancellationToken);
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

        if (replaced.HasFlag(MediaCastRole.Author)) book.Authors = People(authors);
        if (replaced.HasFlag(MediaCastRole.Narrator)) book.Narrators = People(narrators);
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
            case BookDetail.Series: (book.SeriesId, book.SeriesPosition) = (null, null); break;
            case BookDetail.Authors: await SetPeopleAsync(book, [], [], MediaCastRole.Author, cancellationToken); break;
            case BookDetail.Narrators: await SetPeopleAsync(book, [], [], MediaCastRole.Narrator, cancellationToken); break;
        }
    }

    public static string? Limited(string? text, int length) => text == null ? null : Limit(text, length);

    public static string Limit(string text, int length) => text.Length > length ? text[..length] : text;

    private async Task<Actor> EnsurePersonAsync(string name, CancellationToken cancellationToken)
    {
        var lowered = name.ToLowerInvariant();
        var matches = await context.Actors
            .Where(a => a.Name.ToLower() == lowered)
            .Select(a => new { Person = a, WorksOnBooks = a.Roles.Any(r => r.MediaItem is Book) })
            .ToListAsync(cancellationToken);
        var match = matches.Count == 1 ? matches[0] : matches.FirstOrDefault(m => m.WorksOnBooks);
        if (match != null) return match.Person;

        var person = new Actor { Name = name, IsCustom = true };
        context.Actors.Add(person);
        await context.SaveChangesAsync(cancellationToken);
        return person;
    }

    private static string? People(IReadOnlyList<string> names) => names.Count == 0 ? null : Limit(string.Join(", ", names), LongestPeople);
}

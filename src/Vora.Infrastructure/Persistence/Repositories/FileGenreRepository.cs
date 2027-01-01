using Microsoft.EntityFrameworkCore;
using Vora.Application.Books.Scanning;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;

namespace Vora.Infrastructure.Persistence.Repositories;

public class FileGenreRepository(VoraDbContext context) : IFileGenreRepository
{
    public async Task<List<TitleAwaitingGenres>> GetAwaitingAsync(Guid libraryId, CancellationToken cancellationToken = default)
    {
        var books = await FilesOf(context.Books.Where(b => b.LibraryId == libraryId && b.GenreNames == null)).ToListAsync(cancellationToken);
        var comics = await FilesOf(context.ComicIssues.Where(i => i.LibraryId == libraryId && i.Keywords == null)).ToListAsync(cancellationToken);
        return [.. Unlocked(books, nameof(Book.GenreNames)), .. Unlocked(comics, nameof(MediaItem.Keywords))];
    }

    public async Task SaveAsync(IReadOnlyDictionary<Guid, IReadOnlyList<string>> genres, CancellationToken cancellationToken = default)
    {
        var ids = genres.Keys.ToList();
        foreach (var book in await context.Books.Where(b => ids.Contains(b.Id) && b.GenreNames == null).ToListAsync(cancellationToken)) book.GenreNames = genres[book.Id].ToList();
        foreach (var issue in await context.ComicIssues.Where(i => ids.Contains(i.Id) && i.Keywords == null).ToListAsync(cancellationToken)) issue.Keywords = genres[issue.Id].ToList();
        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
    }

    private sealed record TitleFile(Guid Id, string FilePath, List<string> LockedFields);

    private static IEnumerable<TitleAwaitingGenres> Unlocked(List<TitleFile> titles, string field) =>
        titles.Where(t => !t.LockedFields.Contains(field, StringComparer.OrdinalIgnoreCase)).Select(t => new TitleAwaitingGenres(t.Id, t.FilePath));

    private static IQueryable<TitleFile> FilesOf(IQueryable<MediaItem> titles) =>
        titles
            .AsNoTracking()
            .Where(m => m.MissingSince == null && m.MediaParts.Any())
            .OrderBy(m => m.Id)
            .Select(m => new TitleFile(m.Id, m.MediaParts.OrderBy(p => p.PartNumber).ThenBy(p => p.FilePath).Select(p => p.FilePath).First(), m.LockedFields));
}

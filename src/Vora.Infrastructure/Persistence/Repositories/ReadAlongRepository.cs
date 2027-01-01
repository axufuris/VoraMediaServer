using Microsoft.EntityFrameworkCore;
using Vora.Application.Books.ReadAlong;
using Vora.Application.Books.Scanning;
using Vora.Domain.Entities.Books;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class ReadAlongRepository(VoraDbContext context) : IReadAlongRepository
{
    public Task<List<ReadAlongPair>> ListAsync(Guid? bookId = null, CancellationToken cancellationToken = default) =>
        Pairs(bookId == null
            ? context.Books
            : context.Books.Where(b => b.Id == bookId || context.Books.Any(o => o.Id == bookId && o.WorkId != null && o.WorkId == b.WorkId)), bookId)
            .ToListAsync(cancellationToken);

    public Task<ReadAlongPair?> FindAsync(Guid ebookId, Guid audiobookId, CancellationToken cancellationToken = default) =>
        Pairs(context.Books.Where(b => b.Id == ebookId || b.Id == audiobookId), null).FirstOrDefaultAsync(cancellationToken);

    private IQueryable<ReadAlongPair> Pairs(IQueryable<Book> shelf, Guid? bookId) =>
        from ebook in shelf.AsNoTracking()
        where ebook.Format == BookFormat.EBook && !ebook.IsProtected && ebook.MissingSince == null && ebook.WorkId != null && ebook.MediaParts.Any(p => p.Container != EbookFormats.Pdf)
        from audiobook in shelf
        where audiobook.Format == BookFormat.Audiobook && audiobook.MissingSince == null && audiobook.WorkId == ebook.WorkId
            && (bookId == null || ebook.Id == bookId || audiobook.Id == bookId)
        orderby ebook.AddedAt, ebook.Id, audiobook.AddedAt, audiobook.Id
        select new ReadAlongPair
        {
            EbookId = ebook.Id,
            AudiobookId = audiobook.Id,
            Title = ebook.Title,
            Narrators = audiobook.Narrators,
            IsAbridged = audiobook.IsAbridged,
            IsAllowed = ebook.Library.EnableReadAlong && audiobook.Library.EnableReadAlong,
            SaveBesideBook = ebook.Library.SaveReadAlongBesideBooks,
            BookBytes = ebook.MediaParts.Sum(p => p.FileSizeBytes ?? 0),
            AudioBytes = audiobook.MediaParts.Sum(p => p.FileSizeBytes ?? 0),
            Asset = context.ReadAlongAssets.FirstOrDefault(a => a.EbookId == ebook.Id && a.AudiobookId == audiobook.Id)
        };

    public async Task SaveAsync(ReadAlongAsset asset, CancellationToken cancellationToken = default)
    {
        context.ChangeTracker.Clear();
        var isKnown = await context.ReadAlongAssets.AnyAsync(a => a.Id == asset.Id, cancellationToken);
        context.Entry(asset).State = isKnown ? EntityState.Modified : EntityState.Added;
        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
    }

    public Task ForgetAttemptsAsync(Guid? ebookId = null, Guid? audiobookId = null, CancellationToken cancellationToken = default) =>
        context.ReadAlongAssets
            .Where(a => (ebookId == null || a.EbookId == ebookId) && (audiobookId == null || a.AudiobookId == audiobookId))
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.Attempts, 0).SetProperty(a => a.LastError, (string?)null), cancellationToken);

    public async Task<List<string>?> GetEbookPathsAsync(Guid libraryId, CancellationToken cancellationToken = default)
    {
        if (!await context.MediaLibraries.AnyAsync(l => l.Id == libraryId && l.Type == LibraryType.EBook, cancellationToken)) return null;
        return await context.Books
            .AsNoTracking()
            .Where(b => b.LibraryId == libraryId)
            .SelectMany(b => b.MediaParts.Select(p => p.FilePath))
            .ToListAsync(cancellationToken);
    }

    public Task ForgetFilesBesideBooksAsync(Guid libraryId, CancellationToken cancellationToken = default) =>
        context.ReadAlongAssets
            .Where(a => a.Ebook.LibraryId == libraryId)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.IsBesideBook, false), cancellationToken);
}

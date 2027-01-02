using Microsoft.EntityFrameworkCore;
using Vora.Application.Books.Joining;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class WorkIdRepository(VoraDbContext context) : IWorkIdRepository
{
    public async Task<List<BookFilesToFind>> GetWithoutIdsAsync(CancellationToken cancellationToken = default)
    {
        var formats = await context.Books.Where(b => b.MissingSince == null).Select(b => b.Format).Distinct().ToListAsync(cancellationToken);
        if (!formats.Contains(BookFormat.EBook) || !formats.Contains(BookFormat.Audiobook)) return [];

        var books = await context.Books.AsNoTracking()
            .Where(b => b.MissingSince == null && (b.WorkIds == null || b.WorkIds.Count == 0))
            .Select(b => new { b.Id, WasAsked = b.WorkIds != null, Files = b.MediaParts.Select(p => new { p.FilePath, p.FileSizeBytes }).ToList() })
            .AsSplitQuery()
            .ToListAsync(cancellationToken);
        return books.Select(b => new BookFilesToFind(b.Id, b.Files.Select(f => (f.FilePath, f.FileSizeBytes)).ToList(), b.WasAsked)).ToList();
    }

    public async Task SaveAsync(IReadOnlyDictionary<Guid, List<string>> workIds, CancellationToken cancellationToken = default)
    {
        foreach (var some in workIds.Keys.Chunk(500))
        {
            foreach (var book in await context.Books.Where(b => some.Contains(b.Id)).ToListAsync(cancellationToken)) book.WorkIds = workIds[book.Id];
            await context.SaveChangesAsync(cancellationToken);
            context.ChangeTracker.Clear();
        }
    }
}

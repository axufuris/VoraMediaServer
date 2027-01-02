using Microsoft.EntityFrameworkCore;
using Vora.Application.Comics.Text;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class ComicTextRepository(VoraDbContext context) : IComicTextRepository
{
    public Task<List<ComicTextLibrary>> ListLibrariesAsync(CancellationToken cancellationToken = default) =>
        context.MediaLibraries.AsNoTracking()
            .Where(l => l.Type == LibraryType.Comic)
            .OrderBy(l => l.Name).ThenBy(l => l.Id)
            .Select(l => new ComicTextLibrary(l.Id, l.Name, l.ReadComicTextAhead))
            .ToListAsync(cancellationToken);

    public Task<ComicTextLibrary?> FindLibraryAsync(Guid libraryId, CancellationToken cancellationToken = default) =>
        context.MediaLibraries.AsNoTracking()
            .Where(l => l.Id == libraryId && l.Type == LibraryType.Comic)
            .Select(l => new ComicTextLibrary(l.Id, l.Name, l.ReadComicTextAhead))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<List<ComicTextIssue>> ListAsync(Guid libraryId, CancellationToken cancellationToken = default)
    {
        var files = await (
            from issue in context.ComicIssues.AsNoTracking()
            where issue.LibraryId == libraryId && issue.MissingSince == null
            from part in issue.MediaParts
            from read in context.ComicTextReads.AsNoTracking().Where(r => r.MediaPartId == part.Id).DefaultIfEmpty()
            orderby issue.AddedAt descending, issue.Id, part.PartNumber, part.Id
            select new { IssueId = issue.Id, part.Id, part.FilePath, Bytes = part.FileSizeBytes ?? 0, Read = read }).ToListAsync(cancellationToken);

        return files
            .GroupBy(file => file.IssueId)
            .Select(issue => new ComicTextIssue(issue.Key, issue.Select(file => new ComicTextFile(file.Id, file.FilePath, file.Bytes, file.Read)).ToList()))
            .ToList();
    }

    public async Task SaveAsync(ComicTextRead read, long? fileBytes = null, CancellationToken cancellationToken = default) =>
        await context.Database.ExecuteSqlAsync($"""
            INSERT INTO "ComicTextReads" ("MediaPartId", "FileBytes", "Fingerprint", "Version", "PagesRead", "Pages", "Attempts", "LastError", "UpdatedAt")
            SELECT "Id", COALESCE({fileBytes}, "FileSizeBytes", 0), {read.Fingerprint}, {read.Version}, {read.PagesRead}, {read.Pages}, {read.Attempts}, {read.LastError}, {read.UpdatedAt}
            FROM "MediaParts" WHERE "Id" = {read.MediaPartId}
            ON CONFLICT ("MediaPartId") DO UPDATE SET
                "FileBytes" = EXCLUDED."FileBytes", "Fingerprint" = EXCLUDED."Fingerprint", "Version" = EXCLUDED."Version", "PagesRead" = EXCLUDED."PagesRead",
                "Pages" = EXCLUDED."Pages", "Attempts" = EXCLUDED."Attempts", "LastError" = EXCLUDED."LastError", "UpdatedAt" = EXCLUDED."UpdatedAt"
            """, cancellationToken);

    public Task ForgetAttemptsAsync(Guid libraryId, CancellationToken cancellationToken = default) =>
        context.ComicTextReads
            .Where(r => r.Attempts > 0 && context.ComicIssues.Any(i => i.LibraryId == libraryId && i.MediaParts.Any(p => p.Id == r.MediaPartId)))
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.Attempts, 0).SetProperty(r => r.LastError, (string?)null), cancellationToken);
}

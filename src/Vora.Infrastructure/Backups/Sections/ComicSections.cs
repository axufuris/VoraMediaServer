using Microsoft.EntityFrameworkCore;
using Vora.Application.Backups;
using Vora.Domain.Entities.Comics;
using Vora.Infrastructure.Persistence;

namespace Vora.Infrastructure.Backups.Sections;

public sealed class ComicPageEditsBackupSection(VoraDbContext db, BackupReferenceMapper references) : EntityTableBackupSection<ComicPageEdit>(db)
{
    private static readonly BackupRowNoun Noun = new("corrected comic page", "corrected comic pages");

    public override string Key => "library.comic-pages";
    public override string DisplayName => "Comic Panel Corrections";
    public override BackupSectionGroup Group => BackupSectionGroup.Library;
    public override string? DestructiveWarning => "Replaces the panels set by hand in the panel editor.";
    protected override DbSet<ComicPageEdit> Set(VoraDbContext db) => db.ComicPageEdits;

    protected override Task WriteReferencesAsync(IBackupWriter writer, List<ComicPageEdit> rows, CancellationToken ct) =>
        references.WriteIdentitiesAsync(writer, Key, References(rows), ct);

    protected override async Task<List<ComicPageEdit>> PrepareRowsAsync(IBackupReader reader, List<ComicPageEdit> rows, BackupSkipTally tally, CancellationToken ct)
    {
        var resolver = await references.ReadResolverAsync(reader, Key, References(rows), ct);
        var restorable = new List<ComicPageEdit>();
        foreach (var row in rows)
        {
            if (resolver.Resolve(BackupItemKind.MediaItem, row.ComicIssueId) is not { } issueId)
            {
                tally.Skip(Noun, BackupSkipReason.MissingItem);
                continue;
            }
            row.ComicIssueId = issueId;
            restorable.Add(row);
        }
        return BackupTableSync.KeepOnePer(restorable, e => (e.ComicIssueId, e.PageName, e.PageWidth, e.PageHeight), e => e.UpdatedAt, tally, Noun);
    }

    private static BackupItemReferences References(List<ComicPageEdit> rows) =>
        new BackupItemReferences().AddRange(BackupItemKind.MediaItem, rows.Select(r => r.ComicIssueId));
}

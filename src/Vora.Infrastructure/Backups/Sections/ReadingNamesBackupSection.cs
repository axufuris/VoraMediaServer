using Microsoft.EntityFrameworkCore;
using Vora.Application.Backups;
using Vora.Application.Comics.Scanning;
using Vora.Application.Metadata;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Backups.Sections;

public sealed record SavedReadingName(string Name, string Key);

public sealed record SavedReadingNames(string Name, string Key, string? Library, List<SavedReadingName> Others);

public sealed record SavedKeptApart(KeptApartKind Kind, string Key, string Other);

public sealed class ReadingNamesBackupSection(VoraDbContext db, ReferenceWriteGate gate, IComicScanRepository comics) : IBackupSection
{
    private static readonly BackupRowNoun PersonNoun = new("author or narrator", "authors and narrators");
    private static readonly BackupRowNoun SeriesNoun = new("merged or renamed series", "merged or renamed series");

    public string Key => "library.reading-names";
    public string DisplayName => "Merged & Renamed Series and Authors";
    public BackupSectionGroup Group => BackupSectionGroup.Library;
    public bool RequiresExplicitConfirm => false;
    public bool CanGrowLarge => false;
    public string? DestructiveWarning =>
        "Renames and merges the book series, comic series and authors again that were renamed or merged by hand. Scan the libraries before restoring this.";

    public async Task WriteAsync(IBackupWriter writer, CancellationToken ct)
    {
        var people = await db.Actors.AsNoTracking().Where(a => db.PersonNames.Any(n => n.ActorId == a.Id)).OrderBy(a => a.Id)
            .Select(a => new SavedReadingNames(a.Name, string.Empty, null, db.PersonNames.Where(n => n.ActorId == a.Id).OrderBy(n => n.MatchKey).Select(n => new SavedReadingName(n.Name, n.MatchKey)).ToList()))
            .ToListAsync(ct);
        var books = await db.BookSeries.AsNoTracking().Where(s => s.OtherNames.Count > 0).OrderBy(s => s.Id)
            .Select(s => new SavedReadingNames(s.Name, s.MatchKey, null, s.OtherNames.OrderBy(n => n.MatchKey).Select(n => new SavedReadingName(n.Name, n.MatchKey)).ToList()))
            .ToListAsync(ct);
        var comicSeries = await db.ComicSeries.AsNoTracking().Where(s => s.OtherNames.Count > 0).OrderBy(s => s.Id)
            .Select(s => new SavedReadingNames(s.Title, s.SeriesKey, s.Library.Name, s.OtherNames.OrderBy(n => n.SeriesKey).Select(n => new SavedReadingName(n.Name, n.SeriesKey)).ToList()))
            .ToListAsync(ct);

        var keptApart = await db.KeptApart.AsNoTracking().OrderBy(k => k.Kind).ThenBy(k => k.MatchKey).ThenBy(k => k.OtherKey).Select(k => new SavedKeptApart(k.Kind, k.MatchKey, k.OtherKey)).ToListAsync(ct);

        await writer.WriteJsonAsync($"{Key}/kept-apart.json", keptApart, ct);
        await writer.WriteJsonAsync($"{Key}/people.json", people, ct);
        await writer.WriteJsonAsync($"{Key}/book-series.json", books, ct);
        await writer.WriteJsonAsync($"{Key}/comic-series.json", comicSeries, ct);
    }

    public async Task<BackupSectionImportResult> ReadAsync(IBackupReader reader, CancellationToken ct)
    {
        var people = await reader.ReadJsonAsync<List<SavedReadingNames>>($"{Key}/people.json", ct) ?? [];
        var books = await reader.ReadJsonAsync<List<SavedReadingNames>>($"{Key}/book-series.json", ct) ?? [];
        var comicSeries = await reader.ReadJsonAsync<List<SavedReadingNames>>($"{Key}/comic-series.json", ct) ?? [];

        var keptApart = await reader.ReadJsonAsync<List<SavedKeptApart>>($"{Key}/kept-apart.json", ct) ?? [];

        var tally = new BackupSkipTally();
        var restored = 0;
        var changed = new List<Guid>();
        await gate.RunAsync(async () =>
        {
            db.ChangeTracker.Clear();
            foreach (var saved in keptApart) await ReadingNames.KeepApartAsync(db, saved.Kind, saved.Key, saved.Other, ct);
            foreach (var saved in people)
            {
                if (await RestorePersonAsync(saved, ct)) restored++;
                else tally.Skip(PersonNoun, BackupSkipReason.MissingItem);
            }
            foreach (var saved in books)
            {
                if (await RestoreBookSeriesAsync(saved, ct)) restored++;
                else tally.Skip(SeriesNoun, BackupSkipReason.MissingItem);
            }
            foreach (var saved in comicSeries)
            {
                if (await RestoreComicSeriesAsync(saved, ct) is { } id)
                {
                    restored++;
                    changed.Add(id);
                }
                else tally.Skip(SeriesNoun, BackupSkipReason.MissingItem);
            }
            db.ChangeTracker.Clear();
        });
        foreach (var id in changed) await comics.RefreshSeriesAsync(id, ct);
        return tally.ToResult(restored);
    }

    private async Task<bool> RestorePersonAsync(SavedReadingNames saved, CancellationToken ct)
    {
        var person = await PersonAsync(saved.Name, ct);
        foreach (var other in saved.Others)
        {
            if (person != null) break;
            person = await PersonAsync(other.Name, ct);
        }
        if (person == null) return false;

        if (person.Name != saved.Name) await ReadingNames.RenameAsync(db, person, saved.Name, ct);
        foreach (var other in saved.Others)
        {
            if (await PersonAsync(other.Name, ct) is { } split && split.Id != person.Id) await ReadingNames.MergeAsync(db, person, split, ct);
            else await ReadingNames.KnowAsync(db, person, other.Name, ct);
        }
        return true;
    }

    private async Task<Actor?> PersonAsync(string name, CancellationToken ct)
    {
        var exactly = LikePattern.Exactly(name);
        return await db.Actors
            .Where(a => EF.Functions.ILike(a.Name, exactly) && a.Roles.Any(r => r.MediaItem is Book || r.MediaItem is ComicIssue))
            .OrderBy(a => a.Id)
            .FirstOrDefaultAsync(ct);
    }

    private async Task<bool> RestoreBookSeriesAsync(SavedReadingNames saved, CancellationToken ct)
    {
        var keys = saved.Others.Select(o => o.Key).Append(saved.Key).ToList();
        var known = await db.BookSeries.Where(s => keys.Contains(s.MatchKey) || s.OtherNames.Any(n => keys.Contains(n.MatchKey))).OrderBy(s => s.Id).ToListAsync(ct);
        if ((known.FirstOrDefault(s => s.MatchKey == saved.Key) ?? known.FirstOrDefault()) is not { } kept) return false;

        kept.Name = saved.Name;
        foreach (var split in known.Where(s => s.Id != kept.Id)) await ReadingNames.MergeAsync(db, kept, split, ct);
        foreach (var other in saved.Others) await ReadingNames.KnowAsync(db, kept, other.Name, other.Key, ct);
        await ReadingNames.KnowAsync(db, kept, saved.Name, saved.Key, ct);
        await db.SaveChangesAsync(ct);
        return true;
    }

    private async Task<Guid?> RestoreComicSeriesAsync(SavedReadingNames saved, CancellationToken ct)
    {
        var keys = saved.Others.Select(o => o.Key).Append(saved.Key).ToList();
        var known = await db.ComicSeries
            .Where(s => s.Library.Name == saved.Library && (keys.Contains(s.SeriesKey) || s.OtherNames.Any(n => keys.Contains(n.SeriesKey))))
            .OrderBy(s => s.Id)
            .Select(s => new { s.Id, s.SeriesKey, s.LibraryId })
            .ToListAsync(ct);
        if ((known.FirstOrDefault(s => s.SeriesKey == saved.Key) ?? known.FirstOrDefault()) is not { } first) return null;

        foreach (var split in known.Where(s => s.Id != first.Id && s.LibraryId == first.LibraryId))
        {
            var both = await db.ComicSeries.Where(s => s.Id == first.Id || s.Id == split.Id).ToDictionaryAsync(s => s.Id, ct);
            await ReadingNames.MergeAsync(db, both[first.Id], both[split.Id], ct);
        }

        var kept = await db.ComicSeries.FirstAsync(s => s.Id == first.Id, ct);
        var former = kept.Title;
        kept.Title = saved.Name;
        if (!kept.IsLocked(nameof(ComicSeries.SortTitle))) kept.SortTitle = Application.Books.BookNames.SortTitle(kept.Title);
        if (former != kept.Title) await ReadingNames.RenamedAsync(db, kept, former, ct);
        foreach (var other in saved.Others) await ReadingNames.KnowAsync(db, kept, other.Name, other.Key, ct);
        await ReadingNames.KnowAsync(db, kept, saved.Name, saved.Key, ct);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        return first.Id;
    }
}

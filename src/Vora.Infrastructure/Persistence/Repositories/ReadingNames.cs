using Microsoft.EntityFrameworkCore;
using Vora.Application.Books;
using Vora.Application.Comics;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

internal static class ReadingNames
{
    public static async Task RenameAsync(VoraDbContext context, BookSeries series, string name, CancellationToken cancellationToken)
    {
        series.Name = BookReferences.Limit(name, BookReferences.LongestTitle);
        await KnowAsync(context, series, series.Name, $"{AuthorOf(series.MatchKey)}{BookNames.SeriesKey(series.Name, null)}", cancellationToken);
    }

    public static async Task RenamedAsync(VoraDbContext context, ComicSeries series, string former, CancellationToken cancellationToken)
    {
        foreach (var issue in await context.ComicIssues.Where(i => i.ComicSeriesId == series.Id).ToListAsync(cancellationToken)) Retitle(issue, series.Title, former);

        var key = BookNames.TitleKey(series.Title) is { Length: > 0 } letters ? letters : series.Title.ToLowerInvariant();
        await KnowAsync(context, series, series.Title, key, cancellationToken);
    }

    public static async Task RenameAsync(VoraDbContext context, Actor person, string name, CancellationToken cancellationToken)
    {
        var former = person.Name;
        person.Name = BookReferences.Limit(name, BookReferences.LongestTitle);
        if (KnownPeople.KeyOf(former) != KnownPeople.KeyOf(person.Name)) await KnowAsync(context, person, former, cancellationToken);
        var key = KnownPeople.KeyOf(person.Name);
        context.PersonNames.RemoveRange(await context.PersonNames.Where(n => n.ActorId == person.Id && n.MatchKey == key).ToListAsync(cancellationToken));
        await context.SaveChangesAsync(cancellationToken);
        await CreditAgainAsync(context, person.Id, cancellationToken);
    }

    public static async Task KnowAsync(VoraDbContext context, BookSeries series, string name, string key, CancellationToken cancellationToken)
    {
        if (await context.BookSeries.AnyAsync(s => s.MatchKey == key, cancellationToken) || await context.BookSeriesNames.AnyAsync(n => n.MatchKey == key, cancellationToken)) return;
        context.BookSeriesNames.Add(new BookSeriesName { BookSeriesId = series.Id, Name = name, MatchKey = key });
        await context.SaveChangesAsync(cancellationToken);
    }

    public static async Task KnowAsync(VoraDbContext context, ComicSeries series, string name, string key, CancellationToken cancellationToken)
    {
        if (await context.ComicSeries.AnyAsync(s => s.LibraryId == series.LibraryId && s.SeriesKey == key, cancellationToken)
            || await context.ComicSeriesNames.AnyAsync(n => n.LibraryId == series.LibraryId && n.SeriesKey == key, cancellationToken)) return;
        context.ComicSeriesNames.Add(new ComicSeriesName { ComicSeriesId = series.Id, LibraryId = series.LibraryId, Name = name, SeriesKey = key });
        await context.SaveChangesAsync(cancellationToken);
    }

    public static async Task KnowAsync(VoraDbContext context, Actor person, string name, CancellationToken cancellationToken)
    {
        var key = KnownPeople.KeyOf(name);
        if (await context.PersonNames.AnyAsync(n => n.MatchKey == key, cancellationToken)) return;
        context.PersonNames.Add(new PersonName { ActorId = person.Id, Name = BookReferences.Limit(name, BookReferences.LongestTitle), MatchKey = BookReferences.Limit(key, BookReferences.LongestTitle) });
        await context.SaveChangesAsync(cancellationToken);
    }

    public static async Task MergeAsync(VoraDbContext context, BookSeries kept, BookSeries merged, CancellationToken cancellationToken)
    {
        kept.Overview ??= merged.Overview;
        foreach (var book in await context.Books.Where(b => b.SeriesId == merged.Id).ToListAsync(cancellationToken)) book.SeriesId = kept.Id;
        foreach (var name in await context.BookSeriesNames.Where(n => n.BookSeriesId == merged.Id).ToListAsync(cancellationToken)) name.BookSeriesId = kept.Id;
        await MoveFavoritesAsync(context, context.ProfileFavorites.Where(f => f.BookSeriesId == kept.Id), context.ProfileFavorites.Where(f => f.BookSeriesId == merged.Id), favorite => favorite.BookSeriesId = kept.Id, cancellationToken);
        context.BookSeriesNames.Add(new BookSeriesName { BookSeriesId = kept.Id, Name = merged.Name, MatchKey = merged.MatchKey });
        await context.SaveChangesAsync(cancellationToken);
        await context.BookSeries.Where(s => s.Id == merged.Id).ExecuteDeleteAsync(cancellationToken);
        context.Entry(merged).State = EntityState.Detached;
    }

    public static async Task MergeAsync(VoraDbContext context, Actor kept, Actor merged, CancellationToken cancellationToken)
    {
        kept.Biography ??= merged.Biography;
        kept.ProfileImageUrl ??= merged.ProfileImageUrl;

        var credits = await context.MediaCastMembers.AsNoTracking().Where(c => c.ActorId == merged.Id && (c.MediaItem is Book || c.MediaItem is ComicIssue)).ToListAsync(cancellationToken);
        var items = credits.Select(c => c.MediaItemId).ToList();
        var known = await context.MediaCastMembers.Where(c => c.ActorId == kept.Id && items.Contains(c.MediaItemId)).ToDictionaryAsync(c => c.MediaItemId, cancellationToken);
        await context.MediaCastMembers.Where(c => c.ActorId == merged.Id && items.Contains(c.MediaItemId)).ExecuteDeleteAsync(cancellationToken);
        foreach (var credit in credits)
        {
            if (known.TryGetValue(credit.MediaItemId, out var own)) (own.Roles, own.Order) = (own.Roles | credit.Roles, Math.Min(own.Order, credit.Order));
            else context.MediaCastMembers.Add(new MediaCastMember { ActorId = kept.Id, MediaItemId = credit.MediaItemId, Roles = credit.Roles, Order = credit.Order, CharacterName = credit.CharacterName });
        }

        var sources = await context.CatalogLinks.Where(l => l.ActorId == kept.Id).Select(l => l.ProviderId).ToListAsync(cancellationToken);
        foreach (var link in await context.CatalogLinks.Where(l => l.ActorId == merged.Id && !sources.Contains(l.ProviderId)).ToListAsync(cancellationToken)) link.ActorId = kept.Id;
        foreach (var name in await context.PersonNames.Where(n => n.ActorId == merged.Id).ToListAsync(cancellationToken)) name.ActorId = kept.Id;
        await MoveFavoritesAsync(context, context.ProfileFavorites.Where(f => f.ActorId == kept.Id), context.ProfileFavorites.Where(f => f.ActorId == merged.Id), favorite => favorite.ActorId = kept.Id, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        if (KnownPeople.KeyOf(kept.Name) != KnownPeople.KeyOf(merged.Name)) await KnowAsync(context, kept, merged.Name, cancellationToken);

        var (keptAuthor, mergedAuthor) = (BookNames.Key(kept.Name) + "|", BookNames.Key(merged.Name) + "|");
        if (keptAuthor != mergedAuthor && mergedAuthor.Length > 1)
        {
            foreach (var series in await context.BookSeries.Where(s => s.MatchKey.StartsWith(mergedAuthor)).ToListAsync(cancellationToken))
            {
                var key = keptAuthor + series.MatchKey[mergedAuthor.Length..];
                if (await context.BookSeries.FirstOrDefaultAsync(s => s.MatchKey == key, cancellationToken) is { } same) await MergeAsync(context, same, series, cancellationToken);
            }
        }

        await CreditAgainAsync(context, kept.Id, cancellationToken);
        if (merged is { IsCustom: true, TmdbId: 0, TvdbId: 0 } && !await context.MediaCastMembers.AnyAsync(c => c.ActorId == merged.Id, cancellationToken))
        {
            context.Entry(merged).State = EntityState.Detached;
            await context.Actors.Where(a => a.Id == merged.Id).ExecuteDeleteAsync(cancellationToken);
        }
    }

    public static async Task MergeAsync(VoraDbContext context, ComicSeries kept, ComicSeries merged, CancellationToken cancellationToken)
    {
        kept.Overview ??= merged.Overview;
        kept.ContentRating ??= merged.ContentRating;
        kept.PosterUrl ??= merged.PosterUrl;
        kept.OriginalPosterUrl ??= merged.OriginalPosterUrl;

        var emptied = new List<Guid>();
        var duplicates = new List<Guid>();
        var runs = await context.ComicRuns.Where(r => r.ComicSeriesId == kept.Id).OrderBy(r => r.StartYear).ThenBy(r => r.VolumeNumber).ThenBy(r => r.Id).ToListAsync(cancellationToken);
        foreach (var run in await context.ComicRuns.Where(r => r.ComicSeriesId == merged.Id).OrderBy(r => r.StartYear).ThenBy(r => r.Id).ToListAsync(cancellationToken))
        {
            var issues = await context.ComicIssues.Include(i => i.MediaParts).Where(i => i.ComicRunId == run.Id).ToListAsync(cancellationToken);
            foreach (var issue in issues)
            {
                issue.ComicSeriesId = kept.Id;
                Retitle(issue, kept.Title, merged.Title);
            }

            var same = ComicRunChoice.From(runs, run.StartYear, run.VolumeNumber);
            if (same == null)
            {
                run.ComicSeriesId = kept.Id;
                runs.Add(run);
                continue;
            }

            same.StartYear ??= run.StartYear;
            same.VolumeNumber ??= run.VolumeNumber;
            same.Publisher ??= run.Publisher;
            same.ComicVineId ??= run.ComicVineId;
            var twins = await context.ComicIssues.Include(i => i.MediaParts).Where(i => i.ComicRunId == same.Id).ToDictionaryAsync(i => i.IssueKey, cancellationToken);
            foreach (var issue in issues)
            {
                if (!twins.TryGetValue(issue.IssueKey, out var twin))
                {
                    issue.ComicRunId = same.Id;
                    continue;
                }
                await FoldAsync(context, twin, issue, cancellationToken);
                duplicates.Add(issue.Id);
            }

            var sources = await context.CatalogLinks.Where(l => l.ComicRunId == same.Id).Select(l => l.ProviderId).ToListAsync(cancellationToken);
            foreach (var link in await context.CatalogLinks.Where(l => l.ComicRunId == run.Id && !sources.Contains(l.ProviderId)).ToListAsync(cancellationToken)) link.ComicRunId = same.Id;
            emptied.Add(run.Id);
        }

        foreach (var name in await context.ComicSeriesNames.Where(n => n.ComicSeriesId == merged.Id).ToListAsync(cancellationToken)) name.ComicSeriesId = kept.Id;
        context.ComicSeriesNames.Add(new ComicSeriesName { ComicSeriesId = kept.Id, LibraryId = kept.LibraryId, Name = merged.Title, SeriesKey = merged.SeriesKey });
        await ItemMerge.MoveUserDataAsync(context, merged.Id, kept.Id);
        await ItemMerge.MoveCollectionMembershipsAsync(context, merged.Id, kept.Id);
        await ItemMerge.MoveReadingDataAsync(context, merged.Id, kept.Id, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();

        await context.MediaItems.Where(m => duplicates.Contains(m.Id)).ExecuteDeleteAsync(cancellationToken);
        await context.ComicRuns.Where(r => emptied.Contains(r.Id)).ExecuteDeleteAsync(cancellationToken);
        await context.MediaItems.Where(m => m.Id == merged.Id).ExecuteDeleteAsync(cancellationToken);
    }

    private static async Task FoldAsync(VoraDbContext context, ComicIssue kept, ComicIssue duplicate, CancellationToken cancellationToken)
    {
        var next = kept.MediaParts.Select(p => p.PartNumber).DefaultIfEmpty(0).Max() + 1;
        foreach (var part in duplicate.MediaParts.OrderBy(p => p.PartNumber).ToList())
        {
            duplicate.MediaParts.Remove(part);
            part.MediaItemId = kept.Id;
            part.PartNumber = next++;
            kept.MediaParts.Add(part);
        }
        if (duplicate.MissingSince == null) kept.MissingSince = null;
        kept.PosterUrl ??= duplicate.PosterUrl;
        kept.OriginalPosterUrl ??= duplicate.OriginalPosterUrl;
        await ItemMerge.MoveUserDataAsync(context, duplicate.Id, kept.Id);
        await ItemMerge.MoveCollectionMembershipsAsync(context, duplicate.Id, kept.Id);
        await ItemMerge.MoveReadingDataAsync(context, duplicate.Id, kept.Id, cancellationToken);
    }

    public static async Task CreditAgainAsync(VoraDbContext context, Guid personId, CancellationToken cancellationToken)
    {
        foreach (var book in await context.Books.AsSplitQuery().Include(b => b.Cast).ThenInclude(c => c.Actor).Where(b => b.Cast.Any(c => c.ActorId == personId)).OrderBy(b => b.Id).ToListAsync(cancellationToken))
        {
            book.Authors = Credited(book, MediaCastRole.Author) ?? book.Authors;
            book.Narrators = Credited(book, MediaCastRole.Narrator) ?? book.Narrators;
        }
        foreach (var issue in await context.ComicIssues.AsSplitQuery().Include(i => i.Cast).ThenInclude(c => c.Actor).Where(i => i.Cast.Any(c => c.ActorId == personId)).OrderBy(i => i.Id).ToListAsync(cancellationToken))
        {
            issue.Writers = Credited(issue, MediaCastRole.Writer) ?? issue.Writers;
        }
        await context.SaveChangesAsync(cancellationToken);
    }

    private static string? Credited(MediaItem item, MediaCastRole role) =>
        KnownPeople.Credited(item.Cast.Where(c => c.Roles.HasFlag(role)).OrderBy(c => c.Order).Select(c => c.Actor.Name));

    private static void Retitle(ComicIssue issue, string seriesTitle, string formerSeriesTitle)
    {
        if (issue.IsLocked(nameof(ComicIssue.Title))) return;
        issue.Title = BookReferences.Limit(ComicTitles.Under(seriesTitle, formerSeriesTitle, issue.Title), BookReferences.LongestTitle);
        if (!issue.IsLocked(nameof(ComicIssue.SortTitle))) issue.SortTitle = BookNames.SortTitle(issue.Title);
    }

    public static async Task KeepApartAsync(VoraDbContext context, KeptApartKind kind, string key, string other, CancellationToken cancellationToken)
    {
        if (key == other || await context.KeptApart.AnyAsync(k => k.Kind == kind && (k.MatchKey == key && k.OtherKey == other || k.MatchKey == other && k.OtherKey == key), cancellationToken)) return;
        context.KeptApart.Add(new KeptApart { Kind = kind, MatchKey = key, OtherKey = other });
        await context.SaveChangesAsync(cancellationToken);
    }

    public static async Task AllowTogetherAsync(VoraDbContext context, BookSeries one, BookSeries other, CancellationToken cancellationToken)
    {
        var first = await context.BookSeriesNames.Where(n => n.BookSeriesId == one.Id).Select(n => n.MatchKey).ToListAsync(cancellationToken);
        var second = await context.BookSeriesNames.Where(n => n.BookSeriesId == other.Id).Select(n => n.MatchKey).ToListAsync(cancellationToken);
        await AllowTogetherAsync(context, KeptApartKind.BookSeries, [one.MatchKey, .. first], [other.MatchKey, .. second], cancellationToken);
    }

    public static async Task AllowTogetherAsync(VoraDbContext context, Actor one, Actor other, CancellationToken cancellationToken)
    {
        var first = await context.PersonNames.Where(n => n.ActorId == one.Id).Select(n => n.MatchKey).ToListAsync(cancellationToken);
        var second = await context.PersonNames.Where(n => n.ActorId == other.Id).Select(n => n.MatchKey).ToListAsync(cancellationToken);
        await AllowTogetherAsync(context, KeptApartKind.Person, [KnownPeople.KeyOf(one.Name), .. first], [KnownPeople.KeyOf(other.Name), .. second], cancellationToken);
    }

    private static Task AllowTogetherAsync(VoraDbContext context, KeptApartKind kind, List<string> one, List<string> other, CancellationToken cancellationToken) =>
        context.KeptApart
            .Where(k => k.Kind == kind && (one.Contains(k.MatchKey) && other.Contains(k.OtherKey) || other.Contains(k.MatchKey) && one.Contains(k.OtherKey)))
            .ExecuteDeleteAsync(cancellationToken);

    private static string AuthorOf(string seriesKey) => seriesKey[..Math.Max(0, seriesKey.IndexOf('|', StringComparison.Ordinal))];

    private static async Task MoveFavoritesAsync(VoraDbContext context, IQueryable<ProfileFavorite> kept, IQueryable<ProfileFavorite> merged, Action<ProfileFavorite> move, CancellationToken cancellationToken)
    {
        var owners = await kept.Select(f => f.ProfileId).ToHashSetAsync(cancellationToken);
        foreach (var favorite in await merged.ToListAsync(cancellationToken))
        {
            if (owners.Add(favorite.ProfileId)) move(favorite);
            else context.Remove(favorite);
        }
    }
}

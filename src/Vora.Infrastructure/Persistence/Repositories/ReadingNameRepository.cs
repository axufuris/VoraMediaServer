using Microsoft.EntityFrameworkCore;
using Vora.Application.Books.Editing;
using Vora.Application.Metadata;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class ReadingNameRepository(VoraDbContext context, ReferenceWriteGate gate) : IReadingNameRepository
{
    public async Task<KnownNamesVM?> GetAsync(NamedKind kind, Guid id, CancellationToken cancellationToken = default)
    {
        var name = await (kind switch
        {
            NamedKind.BookSeries => context.BookSeries.Where(s => s.Id == id).Select(s => (string?)s.Name),
            NamedKind.Person => context.Actors.Where(a => a.Id == id).Select(a => (string?)a.Name),
            _ => context.ComicSeries.Where(s => s.Id == id).Select(s => (string?)s.Title)
        }).FirstOrDefaultAsync(cancellationToken);
        if (name == null) return null;

        var others = await (kind switch
        {
            NamedKind.BookSeries => context.BookSeriesNames.Where(n => n.BookSeriesId == id).Select(n => new OtherNameVM { Id = n.Id, Name = n.Name }),
            NamedKind.Person => context.PersonNames.Where(n => n.ActorId == id).Select(n => new OtherNameVM { Id = n.Id, Name = n.Name }),
            _ => context.ComicSeriesNames.Where(n => n.ComicSeriesId == id).Select(n => new OtherNameVM { Id = n.Id, Name = n.Name })
        }).ToListAsync(cancellationToken);
        return new KnownNamesVM { Id = id, Name = name, OtherNames = others.Where(other => other.Name != name).OrderBy(other => other.Name, StringComparer.CurrentCultureIgnoreCase).ToList() };
    }

    public Task<NameChange> RenameAsync(NamedKind kind, Guid id, string name, CancellationToken cancellationToken = default) =>
        WithinGateAsync(async () =>
        {
            switch (kind)
            {
                case NamedKind.BookSeries when await context.BookSeries.FirstOrDefaultAsync(s => s.Id == id, cancellationToken) is { } series:
                    await ReadingNames.RenameAsync(context, series, name, cancellationToken);
                    return NameChange.Done;
                case NamedKind.Person when await context.Actors.FirstOrDefaultAsync(a => a.Id == id, cancellationToken) is { } person:
                    if (await BelongsToAnotherAsync(id, name, cancellationToken)) return NameChange.InUse;
                    await ReadingNames.RenameAsync(context, person, name, cancellationToken);
                    return NameChange.Done;
                default:
                    return NameChange.NotFound;
            }
        }, NameChange.NotFound, cancellationToken);

    public Task<NameChange> AddNameAsync(Guid personId, string name, CancellationToken cancellationToken = default) =>
        WithinGateAsync(async () =>
        {
            if (await context.Actors.FirstOrDefaultAsync(a => a.Id == personId, cancellationToken) is not { } person) return NameChange.NotFound;
            if (KnownPeople.KeyOf(person.Name) == KnownPeople.KeyOf(name)) return NameChange.NotAllowed;
            if (await BelongsToAnotherAsync(personId, name, cancellationToken)) return NameChange.InUse;
            await ReadingNames.KnowAsync(context, person, name, cancellationToken);
            return NameChange.Done;
        }, NameChange.NotFound, cancellationToken);

    public Task<NamesMerged> MergeAsync(NamedKind kind, Guid keptId, Guid mergedId, CancellationToken cancellationToken = default) =>
        WithinGateAsync(async () =>
        {
            switch (kind)
            {
                case NamedKind.BookSeries:
                    var series = await context.BookSeries.Where(s => s.Id == keptId || s.Id == mergedId).ToDictionaryAsync(s => s.Id, cancellationToken);
                    if (series.Count != 2) return NamesMerged.NotFound;
                    await ReadingNames.AllowTogetherAsync(context, series[keptId], series[mergedId], cancellationToken);
                    await ReadingNames.MergeAsync(context, series[keptId], series[mergedId], cancellationToken);
                    return new NamesMerged(NameChange.Done, []);
                case NamedKind.Person:
                    var people = await context.Actors.Where(a => a.Id == keptId || a.Id == mergedId).ToDictionaryAsync(a => a.Id, cancellationToken);
                    if (people.Count != 2) return NamesMerged.NotFound;
                    await ReadingNames.AllowTogetherAsync(context, people[keptId], people[mergedId], cancellationToken);
                    await ReadingNames.MergeAsync(context, people[keptId], people[mergedId], cancellationToken);
                    return new NamesMerged(NameChange.Done, []);
                default:
                    var comics = await context.ComicSeries.Where(s => s.Id == keptId || s.Id == mergedId).ToDictionaryAsync(s => s.Id, cancellationToken);
                    if (comics.Count != 2) return NamesMerged.NotFound;
                    if (comics[keptId].LibraryId != comics[mergedId].LibraryId) return new NamesMerged(NameChange.NotAllowed, []);
                    await ReadingNames.MergeAsync(context, comics[keptId], comics[mergedId], cancellationToken);
                    return new NamesMerged(NameChange.Done, [keptId]);
            }
        }, NamesMerged.NotFound, cancellationToken);

    public Task<NameForgotten> ForgetAsync(NamedKind kind, Guid id, Guid nameId, CancellationToken cancellationToken = default) =>
        WithinGateAsync(async () =>
        {
            await KeepApartAsync(kind, id, nameId, cancellationToken);
            var removed = await (kind switch
            {
                NamedKind.BookSeries => context.BookSeriesNames.Where(n => n.Id == nameId && n.BookSeriesId == id).ExecuteDeleteAsync(cancellationToken),
                NamedKind.Person => context.PersonNames.Where(n => n.Id == nameId && n.ActorId == id).ExecuteDeleteAsync(cancellationToken),
                _ => context.ComicSeriesNames.Where(n => n.Id == nameId && n.ComicSeriesId == id).ExecuteDeleteAsync(cancellationToken)
            });
            if (removed == 0) return new NameForgotten(false, []);

            IQueryable<MediaItem> titles = kind switch
            {
                NamedKind.BookSeries => context.Books.Where(b => b.SeriesId == id),
                NamedKind.Person => context.MediaItems.Where(m => (m is Book || m is ComicIssue) && m.Cast.Any(c => c.ActorId == id)),
                _ => context.ComicIssues.Where(i => i.ComicSeriesId == id)
            };
            var libraries = await titles.Select(m => m.LibraryId).Distinct().ToListAsync(cancellationToken);
            await context.MediaParts.Where(p => titles.Any(m => m.Id == p.MediaItemId)).ExecuteUpdateAsync(set => set.SetProperty(p => p.LastAnalyzedAt, (DateTime?)null), cancellationToken);
            return new NameForgotten(true, libraries);
        }, new NameForgotten(false, []), cancellationToken);

    private async Task KeepApartAsync(NamedKind kind, Guid id, Guid nameId, CancellationToken cancellationToken)
    {
        if (kind == NamedKind.BookSeries && await context.BookSeriesNames.Where(n => n.Id == nameId && n.BookSeriesId == id).Select(n => new { n.MatchKey, Kept = n.BookSeries.MatchKey }).FirstOrDefaultAsync(cancellationToken) is { } series)
        {
            await ReadingNames.KeepApartAsync(context, KeptApartKind.BookSeries, series.MatchKey, series.Kept, cancellationToken);
        }
        if (kind == NamedKind.Person && await context.PersonNames.Where(n => n.Id == nameId && n.ActorId == id).Select(n => new { n.MatchKey, Kept = n.Actor.Name }).FirstOrDefaultAsync(cancellationToken) is { } person)
        {
            await ReadingNames.KeepApartAsync(context, KeptApartKind.Person, person.MatchKey, KnownPeople.KeyOf(person.Kept), cancellationToken);
        }
    }

    private async Task<bool> BelongsToAnotherAsync(Guid personId, string name, CancellationToken cancellationToken)
    {
        var key = KnownPeople.KeyOf(name);
        var exactly = LikePattern.Exactly(name);
        return await context.PersonNames.AnyAsync(n => n.MatchKey == key && n.ActorId != personId, cancellationToken)
            || await context.Actors.AnyAsync(a => a.Id != personId && EF.Functions.ILike(a.Name, exactly) && a.Roles.Any(r => r.MediaItem is Book || r.MediaItem is ComicIssue), cancellationToken);
    }

    private async Task<T> WithinGateAsync<T>(Func<Task<T>> change, T otherwise, CancellationToken cancellationToken)
    {
        var result = otherwise;
        await gate.RunAsync(async () =>
        {
            context.ChangeTracker.Clear();
            try
            {
                await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
                result = await change();
                await context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            finally
            {
                context.ChangeTracker.Clear();
            }
        });
        return result;
    }
}

using Microsoft.EntityFrameworkCore;
using Pgvector.EntityFrameworkCore;
using Vora.Application.Ai;
using Vora.Application.Media;
using Vora.Application.Recommendations.Reading;
using Vora.Application.SmartLists;
using Vora.Domain.Entities.Ai;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class ReadingTasteRepository(VoraDbContext context) : IReadingTasteRepository
{
    private const double FarthestAlike = 0.70;
    private const double FarthestFromAnIdea = 0.80;
    private const MediaCastRole BookPeople = MediaCastRole.Author | MediaCastRole.Narrator;
    private const MediaCastRole ComicPeople = MediaCastRole.Writer | MediaCastRole.Penciller;

    public async Task<ReadingFacts> GetFactsAsync(Guid profileId, ReadingShelfKind kind, CancellationToken cancellationToken = default)
    {
        var people = await context.ProfileFavorites.AsNoTracking()
            .Where(f => f.ProfileId == profileId && f.ActorId != null)
            .Select(f => f.ActorId)
            .ToListAsync(cancellationToken);
        var (titles, marks) = kind is ReadingShelfKind.Book or ReadingShelfKind.Audiobook
            ? (await BooksAsync(cancellationToken), await BookMarksAsync(profileId, cancellationToken))
            : (await ComicsAsync(cancellationToken), await ComicMarksAsync(profileId, cancellationToken));
        return new ReadingFacts(titles, marks, people.OfType<Guid>().ToHashSet());
    }

    public async Task<DateTime?> GetLastActivityAsync(Guid profileId, CancellationToken cancellationToken = default)
    {
        var states = context.UserReadingStates.Where(s => s.ProfileId == profileId);
        var started = await states.MaxAsync(s => s.StartedAt, cancellationToken);
        var finished = await states.Where(s => s.IsFinished).MaxAsync(s => (DateTime?)s.UpdatedAt, cancellationToken);
        var rated = await context.UserMediaRatings.Where(r => r.ProfileId == profileId).MaxAsync(r => (DateTime?)r.RatedAt, cancellationToken);
        var favorite = await context.ProfileFavorites.Where(f => f.ProfileId == profileId).MaxAsync(f => (DateTime?)f.AddedAt, cancellationToken);
        return new[] { started, finished, rated, favorite }.Max();
    }

    public async Task<ReadingShelfKind?> GetLibraryKindAsync(Guid libraryId, CancellationToken cancellationToken = default) =>
        await context.MediaLibraries.AsNoTracking().Where(l => l.Id == libraryId).Select(l => (LibraryType?)l.Type).FirstOrDefaultAsync(cancellationToken) switch
        {
            LibraryType.EBook => ReadingShelfKind.Book,
            LibraryType.Audiobook => ReadingShelfKind.Audiobook,
            LibraryType.Comic => ReadingShelfKind.ComicSeries,
            _ => null
        };

    public async Task<List<Guid>> GetNearestAsync(Guid titleId, ReadingShelfKind kind, Guid? libraryId, int count, CancellationToken cancellationToken = default)
    {
        var seed = await context.MediaItemEmbeddings.AsNoTracking()
            .Where(e => e.MediaItemId == titleId && e.Embedding != null)
            .Select(e => new { e.Embedding, e.Model })
            .FirstOrDefaultAsync(cancellationToken);
        return seed?.Embedding == null
            ? []
            : await NearestAsync(seed.Embedding, seed.Model ?? AiConnection.OpenAiEmbeddingModel, kind, libraryId, count, FarthestAlike, cancellationToken);
    }

    public Task<List<Guid>> GetNearestAsync(float[] vector, string embeddingModel, ReadingShelfKind kind, Guid? libraryId, int count, CancellationToken cancellationToken = default) =>
        NearestAsync(new Pgvector.Vector(vector), embeddingModel, kind, libraryId, count, FarthestFromAnIdea, cancellationToken);

    public async Task<HashSet<Guid>> GetOpenableAsync(IReadOnlyCollection<Guid> titleIds, MediaAccessFilter access, IReadOnlyCollection<Guid> libraryIds, IReadOnlyCollection<Guid> excludedLibraryIds, CancellationToken cancellationToken = default)
    {
        if (titleIds.Count == 0) return [];
        var ids = titleIds.ToList();
        var titles = context.MediaItems.AsNoTracking().Where(MediaAccessRules.Openable(access)).Where(m => ids.Contains(m.Id));
        if (libraryIds.Count > 0)
        {
            var wanted = libraryIds.ToList();
            titles = titles.Where(m => wanted.Contains(m.LibraryId));
        }
        if (excludedLibraryIds.Count > 0)
        {
            var left = excludedLibraryIds.ToList();
            titles = titles.Where(m => !left.Contains(m.LibraryId));
        }
        return await titles.Select(m => m.Id).ToHashSetAsync(cancellationToken);
    }

    private async Task<List<Guid>> NearestAsync(Pgvector.Vector vector, string model, ReadingShelfKind kind, Guid? libraryId, int count, double farthest, CancellationToken cancellationToken)
    {
        var legacy = AiConnection.IsLegacyStamp(model);
        var near = context.MediaItemEmbeddings.AsNoTracking()
            .Where(e => e.Embedding != null && (e.Model == model || (legacy && e.Model == null)))
            .Where(e => e.MediaItem.MissingSince == null);
        near = kind switch
        {
            ReadingShelfKind.Book => near.Where(e => e.MediaItem is Book && ((Book)e.MediaItem).Format == BookFormat.EBook),
            ReadingShelfKind.Audiobook => near.Where(e => e.MediaItem is Book && ((Book)e.MediaItem).Format == BookFormat.Audiobook),
            _ => near.Where(e => e.MediaItem is ComicSeries)
        };
        if (libraryId is { } library) near = near.Where(e => e.MediaItem.LibraryId == library);

        return VectorSearch.WithinDistance(await VectorSearch.WideAsync(context, count * 4, () => near
            .OrderBy(e => e.Embedding!.CosineDistance(vector))
            .Take(count)
            .Select(e => new VectorSearch.Hit(e.MediaItemId, e.Embedding!.CosineDistance(vector)))
            .ToListAsync(cancellationToken)), farthest);
    }

    private async Task<List<ReadingTitle>> BooksAsync(CancellationToken cancellationToken)
    {
        var books = await context.Books.AsNoTracking()
            .Where(b => b.MissingSince == null)
            .Select(b => new { b.Id, b.Title, b.Format, b.LibraryId, b.WorkId, b.SeriesId, b.ThirdPartyRating1, b.Authors, b.GenreNames })
            .ToListAsync(cancellationToken);
        var people = (await context.Books.AsNoTracking()
                .Where(b => b.MissingSince == null)
                .SelectMany(b => b.Cast.Where(c => (c.Roles & BookPeople) != 0).Select(c => new { b.Id, c.ActorId }))
                .ToListAsync(cancellationToken))
            .ToLookup(c => c.Id, c => c.ActorId);
        return books.Select(b => new ReadingTitle(
            b.Id, b.Title, b.Format == BookFormat.Audiobook ? ReadingShelfKind.Audiobook : ReadingShelfKind.Book,
            b.LibraryId, b.WorkId ?? b.Id, b.SeriesId, b.ThirdPartyRating1, b.Authors, b.GenreNames ?? [], people[b.Id].ToList())).ToList();
    }

    private async Task<List<ReadingTitle>> ComicsAsync(CancellationToken cancellationToken)
    {
        var issues = context.ComicIssues.AsNoTracking().Where(i => i.MissingSince == null);
        var series = await context.ComicSeries.AsNoTracking()
            .Where(s => s.MissingSince == null && issues.Any(i => i.ComicSeriesId == s.Id))
            .Select(s => new { s.Id, s.Title, s.LibraryId, s.ThirdPartyRating1, s.Publisher })
            .ToListAsync(cancellationToken);
        var people = (await issues
                .SelectMany(i => i.Cast.Where(c => (c.Roles & ComicPeople) != 0).Select(c => new { i.ComicSeriesId, c.ActorId }))
                .Distinct()
                .ToListAsync(cancellationToken))
            .ToLookup(c => c.ComicSeriesId, c => c.ActorId);
        var topics = (await issues
                .SelectMany(i => i.Topics.Where(t => t.ComicTopic.Kind != ComicTopicKind.StoryArc).Select(t => new { i.ComicSeriesId, t.ComicTopic.Name }))
                .Distinct()
                .ToListAsync(cancellationToken))
            .ToLookup(t => t.ComicSeriesId, t => t.Name);
        var genres = (await issues
                .Where(i => i.Keywords != null && i.Keywords.Count > 0)
                .Select(i => new { i.ComicSeriesId, i.Keywords })
                .Distinct()
                .ToListAsync(cancellationToken))
            .ToLookup(i => i.ComicSeriesId, i => i.Keywords ?? []);
        return series.Select(s => new ReadingTitle(
            s.Id, s.Title, ReadingShelfKind.ComicSeries, s.LibraryId, s.Id, null, s.ThirdPartyRating1, null, genres[s.Id].SelectMany(g => g).Concat(topics[s.Id]).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), people[s.Id].ToList())).ToList();
    }

    private async Task<List<ReadingMark>> BookMarksAsync(Guid profileId, CancellationToken cancellationToken)
    {
        var states = await context.UserReadingStates.AsNoTracking()
            .Where(s => s.ProfileId == profileId && (s.IsFinished || s.Progress > 0) && s.MediaItem is Book)
            .Select(s => new Started(s.MediaItemId, s.LastReadAt ?? s.FinishedAt))
            .ToListAsync(cancellationToken);
        var ratings = await context.UserMediaRatings.AsNoTracking()
            .Where(r => r.ProfileId == profileId && r.MediaItem is Book)
            .Select(r => new Rated(r.MediaItemId, r.Rating, r.RatedAt))
            .ToListAsync(cancellationToken);
        var favorites = await FavoritesAsync(profileId, cancellationToken);
        return Marks(states, ratings, favorites);
    }

    private async Task<List<ReadingMark>> ComicMarksAsync(Guid profileId, CancellationToken cancellationToken)
    {
        var states = await context.UserReadingStates.AsNoTracking()
            .Where(s => s.ProfileId == profileId && (s.IsFinished || s.Progress > 0 || s.PageIndex > 0))
            .Join(context.ComicIssues, s => s.MediaItemId, i => i.Id, (s, i) => new { i.ComicSeriesId, LastReadAt = s.LastReadAt ?? s.FinishedAt })
            .GroupBy(s => s.ComicSeriesId)
            .Select(g => new Started(g.Key, g.Max(s => s.LastReadAt)))
            .ToListAsync(cancellationToken);
        var ratings = await context.UserMediaRatings.AsNoTracking()
            .Where(r => r.ProfileId == profileId && r.MediaItem is ComicSeries)
            .Select(r => new Rated(r.MediaItemId, r.Rating, r.RatedAt))
            .ToListAsync(cancellationToken);
        var favorites = await FavoritesAsync(profileId, cancellationToken);
        return Marks(states, ratings, favorites);
    }

    private Task<List<Guid>> FavoritesAsync(Guid profileId, CancellationToken cancellationToken) =>
        context.ProfileFavorites.AsNoTracking()
            .Where(f => f.ProfileId == profileId && f.MediaItemId != null)
            .Select(f => f.MediaItemId ?? Guid.Empty)
            .ToListAsync(cancellationToken);

    private static List<ReadingMark> Marks(List<Started> started, List<Rated> rated, List<Guid> favorites)
    {
        var read = started.ToDictionary(s => s.Id);
        var ratings = rated.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.At).First());
        var loved = favorites.ToHashSet();
        return read.Keys.Union(ratings.Keys).Union(loved)
            .Select(id => new ReadingMark(id, read.ContainsKey(id), read.GetValueOrDefault(id)?.LastReadAt, ratings.GetValueOrDefault(id)?.Rating, ratings.GetValueOrDefault(id)?.At, loved.Contains(id)))
            .ToList();
    }

    private sealed record Started(Guid Id, DateTime? LastReadAt);
    private sealed record Rated(Guid Id, decimal Rating, DateTime At);
}

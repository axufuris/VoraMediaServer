using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Pgvector.EntityFrameworkCore;
using Vora.Application.Ai;
using Vora.Application.Collections;
using Vora.Application.Libraries.ViewModels;
using Vora.Application.Media;
using Vora.Application.Media.Related;
using Vora.Application.Media.ViewModels;
using Vora.Domain.Entities.Ai;
using Vora.Domain.Entities.Collections;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class RelatedTitlesRepository(VoraDbContext context) : IRelatedTitlesRepository
{
    private const double SimilarDistanceThreshold = 0.70;

    public Task<RelatedSubject?> FindSubjectAsync(Guid mediaItemId) =>
        context.MediaItems
            .AsNoTracking()
            .Where(m => m.Id == mediaItemId)
            .Where(MediaCapabilities.IsBrowsableTitle.Or(MediaCapabilities.IsPartOfATvShow))
            .Select(m => new RelatedSubject(
                m.Id,
                m is Season ? ((Season)m).TvShowId : m is Episode ? ((Episode)m).Season.TvShowId : m.Id,
                m is Season ? ((Season)m).TvShow.TmdbId : m is Episode ? ((Episode)m).Season.TvShow.TmdbId : m.TmdbId,
                m.Library.Type,
                m is Movie ? RelatedSubjectType.Movie
                    : m is TvShow ? RelatedSubjectType.Show
                    : m is Season ? RelatedSubjectType.Season
                    : RelatedSubjectType.Episode,
                m is Season ? ((Season)m).TvShow.Title : m is Episode ? ((Episode)m).Season.TvShow.Title : m.Title,
                m is Season ? ((Season)m).TvShow.ReleaseDate : m is Episode ? ((Episode)m).Season.TvShow.ReleaseDate : m.ReleaseDate))
            .FirstOrDefaultAsync();

    public Task<List<RelatedCollection>> GetCollectionsAsync(RelatedSubject subject, MediaAccessFilter access, DateOnly today, int count)
    {
        var holding = context.Set<CollectionItem>()
            .Where(ci => ci.MediaItemId == subject.TitleId || ci.MediaItemId == subject.ItemId)
            .Select(ci => ci.CollectionId);
        var query = context.Collections.AsNoTracking().Where(c => holding.Contains(c.Id) && !c.Hidden);

        if (!access.HasAllLibraryAccess)
        {
            var allowedLibs = access.AllowedLibraryIds;
            query = query.Where(c => c.LibraryId == null || allowedLibs.Contains(c.LibraryId.Value));
        }

        return query
            .Where(c => !c.SystemGenerated || context.MediaLibraries.Any(l => l.Id == c.LibraryId && l.MinimumCollectionSize > CollectionVisibility.HideAutomatic))
            .InSeason(today)
            .OrderByDescending(c => c.SystemGenerated)
            .ThenBy(c => c.Items.Count)
            .ThenBy(c => c.Title)
            .ThenBy(c => c.Id)
            .Take(count)
            .Select(c => new RelatedCollection(c.Id, c.Title, c.DefaultSort))
            .ToListAsync();
    }

    public Task<List<RelatedMember>> GetMembersAsync(IReadOnlyCollection<Guid> collectionIds, MediaAccessFilter access) =>
        context.Set<CollectionItem>()
            .AsNoTracking()
            .Where(ci => collectionIds.Contains(ci.CollectionId))
            .Where(MediaCapabilities.IsBrowsableTitle.On((CollectionItem ci) => ci.MediaItem))
            .Where(MediaAccessRules.Visible(access).On((CollectionItem ci) => ci.MediaItem))
            .Select(ci => new RelatedMember(
                ci.CollectionId,
                ci.MediaItemId,
                ci.MediaItem.TmdbId,
                ci.MediaItem is Movie,
                ci.MediaItem.SortTitle ?? ci.MediaItem.Title,
                ci.MediaItem.ReleaseDate,
                ci.MediaItem.AddedAt,
                ci.SortOrder,
                ci.MediaItem.Title))
            .ToListAsync();

    public async Task<List<RelatedTitle>> GetSimilarAsync(RelatedSubject subject, IReadOnlyCollection<Guid> shown, MediaAccessFilter access, int count)
    {
        var nearest = await NearestAsync(subject, shown, access, count);
        return nearest.Count > 0 ? nearest : await SharingGenresAsync(subject, shown, access, count);
    }

    public Task<List<LibraryItemVM>> GetTitlesAsync(IReadOnlyCollection<Guid> ids, Guid? profileId) =>
        context.MediaItems
            .AsNoTracking()
            .Where(m => ids.Contains(m.Id))
            .Select(LibraryItemVM.ProjectionFor(profileId, context.UserMediaStates, context.UserMediaRatings))
            .ToListAsync();

    public Task<List<UpNextItemVM>> GetUpNextItemsAsync(IReadOnlyCollection<Guid> ids) =>
        context.MediaItems
            .AsNoTracking()
            .Where(m => ids.Contains(m.Id))
            .Select(m => new UpNextItemVM
            {
                Id = m.Id,
                Title = m.Title,
                Type = m is TvShow ? "TvShow" : "Movie",
                PosterUrl = m.PosterUrl,
                BackgroundUrl = m.BackgroundUrl,
                Overview = m.Overview
            })
            .ToListAsync();

    private static Expression<Func<MediaItem, bool>> Alike(RelatedSubject subject, IReadOnlyCollection<Guid> shown)
    {
        var titleId = subject.TitleId;
        var libraryType = subject.LibraryType;
        return subject.IsMovie
            ? m => m is Movie && m.Id != titleId && m.Library.Type == libraryType && !shown.Contains(m.Id)
            : m => m is TvShow && m.Id != titleId && m.Library.Type == libraryType && !shown.Contains(m.Id);
    }

    private async Task<List<RelatedTitle>> NearestAsync(RelatedSubject subject, IReadOnlyCollection<Guid> shown, MediaAccessFilter access, int count)
    {
        if (!context.Database.IsNpgsql()) return [];

        var seed = await context.Set<MediaItemEmbedding>()
            .AsNoTracking()
            .Where(e => e.MediaItemId == subject.TitleId && e.Embedding != null)
            .Select(e => new { e.Embedding, e.Model })
            .FirstOrDefaultAsync();
        if (seed?.Embedding == null) return [];

        var vector = seed.Embedding;
        var model = seed.Model;
        var legacyModel = AiConnection.OpenAiEmbeddingModel;
        var legacy = model == null || AiConnection.IsLegacyStamp(model);
        var query = context.Set<MediaItemEmbedding>()
            .AsNoTracking()
            .Where(e => e.Embedding != null)
            .Where(e => legacy ? e.Model == null || e.Model == legacyModel : e.Model == model)
            .Where(Alike(subject, shown).On((MediaItemEmbedding e) => e.MediaItem))
            .Where(MediaAccessRules.Visible(access).On((MediaItemEmbedding e) => e.MediaItem));

        var hits = await VectorSearch.WideAsync(context, count * 10, () => query
            .OrderBy(e => e.Embedding!.CosineDistance(vector))
            .Take(count)
            .Select(e => new { e.MediaItemId, e.MediaItem.TmdbId, e.MediaItem.Title, e.MediaItem.ReleaseDate, Distance = e.Embedding!.CosineDistance(vector) })
            .ToListAsync());

        return hits.Where(h => h.Distance < SimilarDistanceThreshold).Select(h => new RelatedTitle(h.MediaItemId, h.TmdbId, h.Title, h.ReleaseDate)).ToList();
    }

    private async Task<List<RelatedTitle>> SharingGenresAsync(RelatedSubject subject, IReadOnlyCollection<Guid> shown, MediaAccessFilter access, int count)
    {
        var genres = await context.MediaItems
            .Where(m => m.Id == subject.TitleId)
            .SelectMany(m => m.Genres.Select(g => g.Id))
            .ToListAsync();
        if (genres.Count == 0) return [];

        return await context.MediaItems
            .AsNoTracking()
            .Where(Alike(subject, shown))
            .Where(MediaAccessRules.Visible(access))
            .Where(m => m.Genres.Any(g => genres.Contains(g.Id)))
            .OrderByDescending(m => m.Genres.Count(g => genres.Contains(g.Id)))
            .ThenBy(m => m.ThirdPartyRating1 == null)
            .ThenByDescending(m => m.ThirdPartyRating1)
            .ThenBy(m => m.Id)
            .Take(count)
            .Select(m => new RelatedTitle(m.Id, m.TmdbId, m.Title, m.ReleaseDate))
            .ToListAsync();
    }
}

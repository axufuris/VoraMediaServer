using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vora.Application.Integrations;
using Vora.Application.Media;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class PublicMediaQueries(VoraDbContext context) : IPublicMediaQueries
{
    private const int MaxResults = 100;

    private static readonly Expression<Func<MediaItem, bool>> TitleOrEpisode = MediaCapabilities.IsBrowsableTitle.Or(m => m is Episode);

    public async Task<List<ApiMediaVM>> GetAsync(IReadOnlyCollection<Guid> ids, MediaAccessFilter? access = null)
    {
        if (ids.Count == 0) return new List<ApiMediaVM>();

        var wanted = ids.Distinct().ToList();
        var query = context.MediaItems.AsNoTracking().Where(m => wanted.Contains(m.Id));
        if (access != null)
        {
            query = query.Where(MediaAccessRules.Visible(access));
        }
        return await query.Select(Projection).ToListAsync();
    }

    public Task<List<ApiMediaVM>> FindByExternalIdAsync(ApiExternalIdKind kind, string value, MediaAccessFilter access)
    {
        var id = value.Trim();
        var query = context.MediaItems.AsNoTracking()
            .Where(TitleOrEpisode)
            .Where(MediaAccessRules.Visible(access));

        query = kind switch
        {
            ApiExternalIdKind.Tmdb => query.Where(m => m.TmdbId == id),
            ApiExternalIdKind.Tvdb => query.Where(m => m.TvdbId == id),
            _ => query.Where(m => m.ImdbId == id)
        };

        return query.OrderBy(m => m.AddedAt).Take(MaxResults).Select(Projection).ToListAsync();
    }

    public Task<ApiPage<ApiMediaVM>> RecentlyAddedAsync(MediaAccessFilter access, Guid? libraryId, ApiMediaType? type, ApiPaging paging)
    {
        var query = OfType(context.MediaItems.AsNoTracking().Where(MediaAccessRules.Visible(access)), type, TitleOrEpisode);

        if (libraryId is { } library)
        {
            query = query.Where(m => m.LibraryId == library);
        }

        return PageAsync(query, query.OrderByDescending(m => m.AddedAt).ThenBy(m => m.Id), paging);
    }

    public Task<ApiPage<ApiMediaVM>> SearchAsync(string text, MediaAccessFilter access, ApiPaging paging)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var query = context.MediaItems.AsNoTracking()
            .Where(MediaCapabilities.IsBrowsableTitle.Or(MediaCapabilities.HasPlayableParts))
            .Where(MediaAccessRules.Visible(access));

        foreach (var word in words)
        {
            var pattern = "%" + EscapeLike(word) + "%";
            query = query.Where(m => EF.Functions.ILike(m.Title, pattern, "\\"));
        }

        var whole = text.Trim();
        var ordered = query
            .OrderBy(m => m.Title.ToLower() == whole.ToLower() ? 0 : 1)
            .ThenBy(MediaCapabilities.IsBrowsableTitle.Not())
            .ThenBy(m => m.Title)
            .ThenBy(m => m.Id);
        return PageAsync(query, ordered, paging);
    }

    public async Task<ApiPage<ApiMediaVM>?> LibraryItemsAsync(Guid libraryId, MediaAccessFilter access, ApiMediaType? type, ApiPaging paging)
    {
        if (!access.HasAllLibraryAccess && !access.AllowedLibraryIds.Contains(libraryId)) return null;
        if (!await context.MediaLibraries.AsNoTracking().AnyAsync(l => l.Id == libraryId)) return null;

        var query = OfType(
            context.MediaItems.AsNoTracking().Where(m => m.LibraryId == libraryId).Where(MediaAccessRules.Visible(access)),
            type,
            MediaCapabilities.IsListedInItsLibrary);
        return await PageAsync(query, query.OrderBy(m => (m.SortTitle ?? m.Title).ToLower()).ThenBy(m => m.Id), paging);
    }

    public async Task<List<ApiMediaVM>?> ChildrenAsync(Guid itemId, MediaAccessFilter access)
    {
        var parent = await context.MediaItems.AsNoTracking()
            .Where(m => m.Id == itemId)
            .Where(MediaAccessRules.Visible(access))
            .Select(m => new { Show = m is TvShow, Season = m is Season })
            .FirstOrDefaultAsync();
        if (parent == null) return null;

        var visible = context.MediaItems.AsNoTracking().Where(MediaAccessRules.Visible(access));
        if (parent.Show)
        {
            return await visible
                .Where(m => m is Season && ((Season)m).TvShowId == itemId)
                .OrderBy(m => ((Season)m).SeasonNumber)
                .ThenBy(m => m.Id)
                .Select(Projection)
                .ToListAsync();
        }

        if (parent.Season)
        {
            return await visible
                .Where(m => m is Episode && ((Episode)m).SeasonId == itemId)
                .OrderBy(m => ((Episode)m).EpisodeNumber)
                .ThenBy(m => m.Id)
                .Select(Projection)
                .ToListAsync();
        }

        return new List<ApiMediaVM>();
    }

    public async Task<ApiWatchStateVM?> WatchStateAsync(Guid profileId, Guid itemId, MediaAccessFilter access)
    {
        var item = await context.MediaItems.AsNoTracking()
            .Where(m => m.Id == itemId)
            .Where(MediaAccessRules.Visible(access))
            .Select(m => new
            {
                Show = m is TvShow,
                Season = m is Season,
                Duration = m.Analysis != null && m.Analysis.Duration.HasValue ? (double?)m.Analysis.Duration.Value.TotalSeconds : null
            })
            .FirstOrDefaultAsync();
        if (item == null) return null;

        if (!item.Show && !item.Season)
        {
            var state = await context.UserMediaStates.AsNoTracking()
                .Where(s => s.ProfileId == profileId && s.MediaItemId == itemId)
                .Select(s => new { s.IsPlayed, s.ResumePositionSeconds, s.LastPlayedAt })
                .FirstOrDefaultAsync();
            return new ApiWatchStateVM
            {
                MediaId = itemId,
                IsWatched = state?.IsPlayed ?? false,
                PositionSeconds = state?.ResumePositionSeconds ?? 0,
                DurationSeconds = item.Duration,
                LastPlayedAt = state?.LastPlayedAt
            };
        }

        var episodes = context.MediaItems.AsNoTracking()
            .Where(MediaAccessRules.Visible(access))
            .Where(m => m is Episode && (((Episode)m).SeasonId == itemId || ((Episode)m).Season.TvShowId == itemId))
            .Select(m => m.Id);
        var total = await episodes.CountAsync();
        var states = context.UserMediaStates.AsNoTracking().Where(s => s.ProfileId == profileId && episodes.Contains(s.MediaItemId));
        var watched = await states.CountAsync(s => s.IsPlayed);
        var lastPlayed = await states.MaxAsync(s => (DateTime?)s.LastPlayedAt);
        return new ApiWatchStateVM
        {
            MediaId = itemId,
            IsWatched = total > 0 && watched >= total,
            LastPlayedAt = lastPlayed,
            WatchedEpisodes = watched,
            TotalEpisodes = total
        };
    }

    public Task<List<ApiProfileVM>> GetProfilesAsync() =>
        context.UserProfiles.AsNoTracking()
            .OrderBy(p => p.User.DisplayName)
            .ThenBy(p => p.Name)
            .ThenBy(p => p.Id)
            .Select(p => new ApiProfileVM { Id = p.Id, Name = p.Name, AccountId = p.UserId, AccountName = p.User.DisplayName })
            .ToListAsync();

    private static IQueryable<MediaItem> OfType(IQueryable<MediaItem> query, ApiMediaType? type, Expression<Func<MediaItem, bool>> otherwise) => type switch
    {
        ApiMediaType.Movie => query.Where(m => m is Movie),
        ApiMediaType.TvShow => query.Where(m => m is TvShow),
        ApiMediaType.Season => query.Where(m => m is Season),
        ApiMediaType.Episode => query.Where(m => m is Episode),
        ApiMediaType.Track => query.Where(m => m is Track),
        _ => query.Where(otherwise)
    };

    private async Task<ApiPage<ApiMediaVM>> PageAsync(IQueryable<MediaItem> filtered, IOrderedQueryable<MediaItem> ordered, ApiPaging paging)
    {
        var total = await filtered.CountAsync();
        var items = await ordered.Skip(paging.Offset).Take(paging.Limit).Select(Projection).ToListAsync();
        return paging.Page(items, total);
    }

    public async Task<List<ApiLibraryVM>> GetLibrariesAsync(MediaAccessFilter access)
    {
        var libraries = context.MediaLibraries.AsNoTracking();
        if (!access.HasAllLibraryAccess)
        {
            var allowed = access.AllowedLibraryIds;
            libraries = libraries.Where(l => allowed.Contains(l.Id));
        }

        var list = await libraries
            .OrderBy(l => l.Name)
            .Select(l => new { l.Id, l.Name, l.Type })
            .ToListAsync();
        if (list.Count == 0) return new List<ApiLibraryVM>();

        var libraryIds = list.Select(l => l.Id).ToList();
        var counts = await context.MediaItems.AsNoTracking()
            .Where(MediaAccessRules.Visible(access))
            .Where(m => libraryIds.Contains(m.LibraryId))
            .GroupBy(m => new { m.LibraryId, Kind = EF.Property<string>(m, "MediaType") })
            .Select(g => new { g.Key.LibraryId, g.Key.Kind, Count = g.Count(), Last = g.Max(m => m.AddedAt) })
            .ToListAsync();

        var albums = await context.Albums.AsNoTracking()
            .Where(a => libraryIds.Contains(a.LibraryId))
            .GroupBy(a => a.LibraryId)
            .Select(g => new { LibraryId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.LibraryId, g => g.Count);

        return list.Select(l =>
        {
            int Count(string kind) => counts.Where(c => c.LibraryId == l.Id && c.Kind == kind).Sum(c => c.Count);
            var forLibrary = counts.Where(c => c.LibraryId == l.Id).ToList();
            return new ApiLibraryVM
            {
                Id = l.Id,
                Name = l.Name,
                Type = l.Type.ToString(),
                Movies = Count("Movie"),
                Shows = Count("TvShow"),
                Seasons = Count("Season"),
                Episodes = Count("Episode"),
                Tracks = Count("Track"),
                Albums = l.Type == LibraryType.Music ? albums.GetValueOrDefault(l.Id) : 0,
                LastAddedAt = forLibrary.Count == 0 ? null : forLibrary.Max(c => c.Last)
            };
        }).ToList();
    }

    public async Task<bool> LibraryHasTitlesAsync(Guid libraryId) =>
        await context.MediaItems.AnyAsync(m => m.LibraryId == libraryId)
        || await context.Albums.AnyAsync(a => a.LibraryId == libraryId);

    public async Task<AddedTitles> AddedSinceAsync(Guid libraryId, DateTime since, Guid? onlyLineageOf)
    {
        var query = context.MediaItems.AsNoTracking()
            .Where(m => m.LibraryId == libraryId && m.AddedAt >= since && m.MissingSince == null);

        if (onlyLineageOf is { } itemId)
        {
            var lineage = await context.MediaItems.AsNoTracking()
                .Where(m => m.Id == itemId)
                .Select(m => new
                {
                    SeasonId = m is Episode ? (Guid?)((Episode)m).SeasonId : null,
                    ShowId = m is Episode ? (Guid?)((Episode)m).Season.TvShowId : m is Season ? (Guid?)((Season)m).TvShowId : null
                })
                .FirstOrDefaultAsync();
            var ids = new List<Guid> { itemId };
            if (lineage?.SeasonId is { } season) ids.Add(season);
            if (lineage?.ShowId is { } show) ids.Add(show);
            query = query.Where(m => ids.Contains(m.Id));
        }

        var titles = await query
            .Where(MediaCapabilities.SupportsMetadataEnrichment)
            .OrderBy(m => m.AddedAt)
            .Select(m => new AddedTitle(
                m.Id,
                m is Movie ? ApiMediaType.Movie : m is TvShow ? ApiMediaType.TvShow : m is Season ? ApiMediaType.Season : ApiMediaType.Episode,
                m is Episode ? (Guid?)((Episode)m).SeasonId : null,
                m is Episode ? (Guid?)((Episode)m).Season.TvShowId : m is Season ? (Guid?)((Season)m).TvShowId : null))
            .ToListAsync();

        var albums = onlyLineageOf != null
            ? new List<AlbumAddedData>()
            : await context.Albums.AsNoTracking()
                .Where(a => a.LibraryId == libraryId && a.AddedAt >= since)
                .OrderBy(a => a.AddedAt)
                .Select(a => new AlbumAddedData(a.Id, a.Title, a.AlbumArtist ?? a.Artist.Name, a.Year, a.LibraryId, a.Library.Name))
                .ToListAsync();

        return new AddedTitles(titles, albums);
    }

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private Expression<Func<MediaItem, ApiMediaVM>> Projection => m => new ApiMediaVM
    {
        Id = m.Id,
        Type = m is Movie ? ApiMediaType.Movie
            : m is TvShow ? ApiMediaType.TvShow
            : m is Season ? ApiMediaType.Season
            : m is Episode ? ApiMediaType.Episode
            : ApiMediaType.Track,
        Title = m.Title,
        Year = m.ReleaseDate.HasValue ? (int?)m.ReleaseDate.Value.Year : null,
        ReleaseDate = m.ReleaseDate,
        ContentRating = m.ContentRating,
        Overview = m.Overview,
        LibraryId = m.LibraryId,
        LibraryName = m.Library.Name,
        Ids = new MediaExternalIds { TmdbId = m.TmdbId, TvdbId = m.TvdbId, ImdbId = m.ImdbId },
        ShowId = m is Episode ? (Guid?)((Episode)m).Season.TvShowId
            : m is Season ? (Guid?)((Season)m).TvShowId
            : null,
        ShowTitle = m is Episode ? ((Episode)m).Season.TvShow.Title
            : m is Season ? ((Season)m).TvShow.Title
            : null,
        ShowIds = m is Episode
            ? new MediaExternalIds { TmdbId = ((Episode)m).Season.TvShow.TmdbId, TvdbId = ((Episode)m).Season.TvShow.TvdbId, ImdbId = ((Episode)m).Season.TvShow.ImdbId }
            : m is Season
                ? new MediaExternalIds { TmdbId = ((Season)m).TvShow.TmdbId, TvdbId = ((Season)m).TvShow.TvdbId, ImdbId = ((Season)m).TvShow.ImdbId }
                : null,
        SeasonNumber = m is Episode ? (int?)((Episode)m).Season.SeasonNumber
            : m is Season ? (int?)((Season)m).SeasonNumber
            : null,
        EpisodeNumber = m is Episode ? (int?)((Episode)m).EpisodeNumber : null,
        EndEpisodeNumber = m is Episode ? ((Episode)m).EndEpisodeNumber : null,
        Artist = m is Track ? ((Track)m).Artist : null,
        Album = m is Track ? context.Albums.Where(a => a.Id == ((Track)m).AlbumId).Select(a => a.Title).FirstOrDefault() : null,
        DurationSeconds = m is Track && ((Track)m).DurationSeconds != null
            ? (double?)((Track)m).DurationSeconds
            : m.Analysis != null && m.Analysis.Duration.HasValue ? (double?)m.Analysis.Duration.Value.TotalSeconds : null,
        PosterUrl = m.PosterUrl,
        AddedAt = m.AddedAt
    };
}

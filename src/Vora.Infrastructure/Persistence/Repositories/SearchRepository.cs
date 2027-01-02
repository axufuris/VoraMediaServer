using Vora.Application.Media;
using Vora.Application.Collections;
using Microsoft.EntityFrameworkCore;
using Vora.Application.Search;
using Vora.Application.Search.ViewModels;
using Vora.Application.VideoPeople.ViewModels;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Extensions;

namespace Vora.Infrastructure.Persistence.Repositories;

public class SearchRepository(VoraDbContext context) : ISearchRepository
{
    public async Task<IEnumerable<MediaSearchResultVM>> SearchMediaAsync(
        string mediaType,
        string query,
        int limit,
        bool hasAllAccess,
        List<Guid> allowedLibs,
        List<string> allowedMovieRatings,
        List<string> allowedTvRatings,
        bool blockUnrated)
    {
        var dbQuery = context.MediaItems.AsNoTracking().AsQueryable();
        dbQuery = dbQuery.ApplyAccessFilters(hasAllAccess, allowedLibs, allowedMovieRatings, allowedTvRatings, blockUnrated);

        if (!hasAllAccess)
        {
            dbQuery = dbQuery.Where(m => allowedLibs.Contains(m.LibraryId));
        }

        dbQuery = mediaType switch
        {
            "Movie" => dbQuery.OfType<Movie>(),
            "TvShow" => dbQuery.OfType<TvShow>(),
            _ => dbQuery
        };

        // Match each word independently (case-insensitive via ILIKE) so results
        // aren't tied to word order or exact spacing — e.g. "avatar water" finds
        // "Avatar: The Way of Water".
        var tokens = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0) return new List<MediaSearchResultVM>();

        foreach (var token in tokens)
        {
            var pattern = $"%{token}%";
            dbQuery = dbQuery.Where(m => EF.Functions.ILike(m.Title, pattern));
        }

        return await dbQuery
            .OrderBy(m => m.Title)
            .Take(limit)
            .Select(MediaSearchResultVM.Projection)
            .ToListAsync();
    }

    public async Task<IEnumerable<ActorSearchResultVM>> SearchActorsAsync(string query, int limit)
    {
        var searchPattern = $"%{query}%";
        return await context.Actors
            .AsNoTracking()
            .Where(a => EF.Functions.ILike(a.Name, searchPattern))
            .Where(a => !a.Roles.Any() || a.Roles.Any(r => !(r.MediaItem is Book || r.MediaItem is ComicIssue)))
            .OrderBy(a => a.Name)
            .Take(limit)
            .Select(ActorSearchResultVM.Projection)
            .ToListAsync();
    }

    public async Task<List<VideoPersonVM>> SearchVideoPeopleAsync(string query, int limit, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var openable = context.MediaItems.AsNoTracking().Where(m => m.Library.Type == LibraryType.HomeVideo).Where(MediaAccessRules.Openable(access));
        var people = context.VideoPeople.AsNoTracking();
        foreach (var pattern in LikePattern.Words(query)) people = people.Where(p => EF.Functions.ILike(p.Name, pattern));

        var start = LikePattern.StartingWith(query.Trim());
        return await people
            .Select(p => new { Person = p, Videos = p.Tags.Count(t => openable.Any(m => m.Id == t.MediaItemId)) })
            .Where(p => p.Videos > 0)
            .OrderBy(p => EF.Functions.ILike(p.Person.Name, start) ? 0 : 1)
            .ThenBy(p => p.Person.Name)
            .Take(limit)
            .Select(p => new VideoPersonVM { Id = p.Person.Id, Name = p.Person.Name, PhotoUrl = p.Person.PhotoUrl, VideoCount = p.Videos })
            .ToListAsync(cancellationToken);
    }

    public async Task<List<BookPersonSearchResultVM>> SearchBookPeopleAsync(string query, int limit, ReadingSearchViewer viewer, CancellationToken cancellationToken = default)
    {
        var (ebooks, audiobooks, comics) = (viewer.ShowsEbooks, viewer.ShowsAudiobooks, viewer.ShowsComics);
        var openable = context.MediaItems
            .AsNoTracking()
            .Where(MediaAccessRules.Openable(viewer.Access))
            .Where(m => (m is Book && ((ebooks && ((Book)m).Format == BookFormat.EBook) || (audiobooks && ((Book)m).Format == BookFormat.Audiobook))) || (comics && m is ComicIssue));
        var credits = context.MediaCastMembers
            .AsNoTracking()
            .Where(c => (c.Roles & BookCrafts.All) != 0)
            .Join(openable, c => c.MediaItemId, m => m.Id, (c, m) => new { c.ActorId, c.Actor.Name, c.Actor.ProfileImageUrl, c.Roles, m.LibraryId, LibraryType = m.Library.Type });
        foreach (var pattern in LikePattern.Words(query)) credits = credits.Where(c => EF.Functions.ILike(c.Name, pattern) || context.PersonNames.Any(n => n.ActorId == c.ActorId && EF.Functions.ILike(n.Name, pattern)));

        var start = LikePattern.StartingWith(query.Trim());
        var people = await credits
            .Select(c => new { c.ActorId, c.Name })
            .Distinct()
            .OrderBy(c => EF.Functions.ILike(c.Name, start) ? 0 : 1)
            .ThenBy(c => c.Name)
            .ThenBy(c => c.ActorId)
            .Take(limit)
            .Select(c => c.ActorId)
            .ToListAsync(cancellationToken);
        if (people.Count == 0) return [];

        var rows = await credits
            .Where(c => people.Contains(c.ActorId))
            .GroupBy(c => new { c.ActorId, c.Name, c.ProfileImageUrl, c.Roles, c.LibraryId, c.LibraryType })
            .Select(g => new { g.Key, Titles = g.Count() })
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(r => r.Key.ActorId)
            .OrderBy(g => people.IndexOf(g.Key))
            .Select(g =>
            {
                var home = g.GroupBy(r => (r.Key.LibraryId, r.Key.LibraryType)).OrderByDescending(l => l.Sum(r => r.Titles)).ThenBy(l => l.Key.LibraryId).First().Key;
                return new BookPersonSearchResultVM
                {
                    Id = g.Key,
                    Name = g.First().Key.Name,
                    ImageUrl = g.First().Key.ProfileImageUrl,
                    Roles = BookCrafts.NamesOf(g.Aggregate(MediaCastRole.None, (known, r) => known | r.Key.Roles)),
                    LibraryId = home.LibraryId,
                    LibraryType = home.LibraryType.ToString(),
                    Titles = g.Sum(r => r.Titles)
                };
            })
            .ToList();
    }

    public async Task<IEnumerable<CollectionSearchResultVM>> SearchCollectionsAsync(string query, int limit, MediaAccessFilter access, DateOnly today)
    {
        var dbQuery = context.Collections.AsNoTracking().AsQueryable();

        if (!access.HasAllLibraryAccess)
        {
            var allowedLibs = access.AllowedLibraryIds;
            dbQuery = dbQuery.Where(c => c.LibraryId == null || allowedLibs.Contains(c.LibraryId.Value));
        }

        var shown = MediaAccessRules.InCollections(access);
        dbQuery = dbQuery.Where(c => c.Items.AsQueryable().Any(shown) && (!c.SystemGenerated || context.MediaLibraries.Any(l =>
            l.Id == c.LibraryId
            && l.MinimumCollectionSize > CollectionVisibility.HideAutomatic
            && c.Items.Count >= l.MinimumCollectionSize)));

        dbQuery = dbQuery.Where(c => !c.Hidden).InSeason(today);

        var searchPattern = $"%{query}%";
        return await dbQuery
            .Where(c => EF.Functions.ILike(c.Title, searchPattern))
            .OrderBy(c => c.SortTitle == null || c.SortTitle.Trim() == "" ? c.Title : c.SortTitle)
            .ThenBy(c => c.Title)
            .Take(limit)
            .Select(CollectionSearchResultVM.Projection)
            .ToListAsync();
    }
}

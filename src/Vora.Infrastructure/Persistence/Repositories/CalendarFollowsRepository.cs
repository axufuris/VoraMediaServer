using Microsoft.EntityFrameworkCore;
using Vora.Application.Calendar;
using Vora.Application.Media;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Discovery;
using Vora.Domain.Entities.Media;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class CalendarFollowsRepository(VoraDbContext context) : ICalendarFollowsRepository
{
    public Task<List<UserWatchlistItem>> GetWatchlistAsync(Guid profileId, CancellationToken cancellationToken = default) =>
        context.UserWatchlistItems.AsNoTracking().Where(entry => entry.ProfileId == profileId).ToListAsync(cancellationToken);

    public Task<HashSet<Guid>> GetShowsBeingWatchedAsync(Guid profileId, IReadOnlyCollection<Guid> showIds, CancellationToken cancellationToken = default) =>
        context.Set<Episode>().AsNoTracking()
            .Where(episode => showIds.Contains(episode.Season.TvShowId))
            .Where(episode => context.UserMediaStates.Any(state => state.ProfileId == profileId && state.MediaItemId == episode.Id && (state.IsPlayed || state.ResumePositionSeconds > 0)))
            .Select(episode => episode.Season.TvShowId)
            .Distinct()
            .ToHashSetAsync(cancellationToken);

    public Task<List<ComicSeriesOnShelf>> GetComicSeriesAsync(Guid profileId, IReadOnlyCollection<string> comicVineIds, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        context.MediaItems.AsNoTracking()
            .Where(MediaAccessRules.Openable(access))
            .OfType<ComicSeries>()
            .SelectMany(series => series.Runs)
            .Where(run => run.ComicVineId != null && comicVineIds.Contains(run.ComicVineId))
            .Select(run => new ComicSeriesOnShelf(
                run.ComicSeriesId,
                run.ComicVineId ?? string.Empty,
                run.ComicSeries.Issues.Any(issue => context.UserReadingStates.Any(state => state.ProfileId == profileId && state.MediaItemId == issue.Id && (state.StartedAt != null || state.LastReadAt != null || state.TimesFinished > 0))),
                context.ProfileFavorites.Any(favorite => favorite.ProfileId == profileId && favorite.MediaItemId == run.ComicSeriesId)))
            .ToListAsync(cancellationToken);

    public async Task<List<BookSeriesOnShelf>> GetBookSeriesAsync(Guid profileId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var openable = context.MediaItems.AsNoTracking().Where(MediaAccessRules.Openable(access)).OfType<Book>();
        return await context.BookSeries.AsNoTracking()
            .Where(series => openable.Any(book => book.SeriesId == series.Id))
            .OrderBy(series => series.Name)
            .ThenBy(series => series.Id)
            .Select(series => new BookSeriesOnShelf(
                series.Id,
                series.Name,
                openable.Where(book => book.SeriesId == series.Id).OrderBy(book => book.SeriesPosition).Select(book => book.Authors).FirstOrDefault(),
                context.ProfileFavorites.Any(favorite => favorite.ProfileId == profileId && favorite.BookSeriesId == series.Id)))
            .ToListAsync(cancellationToken);
    }

    public Task<List<string>> GetFavoritePeopleAsync(Guid profileId, CancellationToken cancellationToken = default) =>
        context.ProfileFavorites.AsNoTracking()
            .Where(favorite => favorite.ProfileId == profileId && favorite.Actor != null)
            .Select(favorite => favorite.Actor == null ? string.Empty : favorite.Actor.Name)
            .ToListAsync(cancellationToken);
}

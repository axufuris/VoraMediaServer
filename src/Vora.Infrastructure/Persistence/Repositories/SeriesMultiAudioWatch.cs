using Microsoft.EntityFrameworkCore;
using Vora.Application.Posters;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Posters;

namespace Vora.Infrastructure.Persistence.Repositories;

internal sealed class SeriesMultiAudioWatch
{
    private readonly VoraDbContext _context;
    private readonly List<WatchedShow> _shows;

    private SeriesMultiAudioWatch(VoraDbContext context, List<WatchedShow> shows)
    {
        _context = context;
        _shows = shows;
    }

    public static Task<SeriesMultiAudioWatch> StartAsync(VoraDbContext context, IReadOnlyCollection<Guid> seasonIds, SeriesCanvases canvases) =>
        StartAsync(context, seasonIds, _ => Task.FromResult(canvases));

    public static Task<SeriesMultiAudioWatch> StartAsync(VoraDbContext context, IReadOnlyCollection<Guid> seasonIds)
    {
        List<OverlayTemplate>? templates = null;
        return StartAsync(context, seasonIds, async libraryId =>
        {
            templates ??= await context.OverlayTemplates.AsNoTracking().ToListAsync();
            return SeriesCanvases.InLibrary(templates, libraryId);
        });
    }

    private static async Task<SeriesMultiAudioWatch> StartAsync(VoraDbContext context, IReadOnlyCollection<Guid> seasonIds, Func<Guid, Task<SeriesCanvases>> canvasesIn)
    {
        var shows = new List<WatchedShow>();
        if (seasonIds.Count == 0) return new SeriesMultiAudioWatch(context, shows);

        var stamped = await context.Set<Season>()
            .AsNoTracking()
            .Where(s => seasonIds.Contains(s.Id) && (s.LastOverlayGeneratedAt != null || s.TvShow.LastOverlayGeneratedAt != null))
            .Select(s => new
            {
                Season = new SeriesSeason(s.Id, s.SeasonNumber),
                s.TvShowId,
                s.LibraryId,
                SeasonStamped = s.LastOverlayGeneratedAt != null,
                ShowStamped = s.TvShow.LastOverlayGeneratedAt != null,
            })
            .ToListAsync();

        foreach (var show in stamped.GroupBy(s => (s.TvShowId, s.LibraryId)))
        {
            var canvases = await canvasesIn(show.Key.LibraryId);
            var seasonPosters = canvases.Seasons
                ? show.Where(s => s.SeasonStamped).Select(s => s.Season.Id).ToHashSet()
                : [];
            var showPoster = canvases.Shows
                && show.Any(s => s.ShowStamped)
                && show.Any(s => OverlayAudioLanguages.IsRegularSeason(s.Season.SeasonNumber));
            if (seasonPosters.Count == 0 && !showPoster) continue;

            var seasons = show.Select(s => s.Season).ToList();
            var before = OverlayAudioLanguages.Series(await SeasonTracksAsync(context, seasons));
            shows.Add(new WatchedShow(show.Key.TvShowId, seasons, seasonPosters, showPoster, before));
        }

        return new SeriesMultiAudioWatch(context, shows);
    }

    public async Task<IReadOnlyList<Guid>> MarkChangedPostersAsync()
    {
        var marked = new List<Guid>();
        foreach (var show in _shows)
        {
            var after = OverlayAudioLanguages.Series(await SeasonTracksAsync(_context, show.Seasons));
            var posters = show.Before.PostersThatDiffer(after, show.ShowId).Where(show.SeasonPosters.Contains).ToList();
            if (show.ShowPoster && show.Before.Show != after.Show && !await AnotherSeasonQualifiesAsync(_context, show))
            {
                posters.Add(show.ShowId);
            }
            if (posters.Count == 0) continue;

            await ClearOverlayStampsAsync(_context, posters);
            marked.Add(show.ShowId);
        }

        return marked;
    }

    public static async Task ClearOverlayStampsAsync(VoraDbContext context, IReadOnlyCollection<Guid> mediaItemIds)
    {
        if (mediaItemIds.Count == 0) return;

        await context.MediaItems
            .Where(m => mediaItemIds.Contains(m.Id) && m.LastOverlayGeneratedAt != null)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.LastOverlayGeneratedAt, (DateTime?)null));
    }

    public static async Task<List<SeriesAudioTrack>> TracksAsync(VoraDbContext context, Guid showOrSeasonId)
    {
        var seasons = await context.Set<Season>()
            .AsNoTracking()
            .Where(s => s.Id == showOrSeasonId || s.TvShowId == showOrSeasonId)
            .Select(s => new SeriesSeason(s.Id, s.SeasonNumber))
            .ToListAsync();

        return await SeasonTracksAsync(context, seasons);
    }

    private static async Task<bool> AnotherSeasonQualifiesAsync(VoraDbContext context, WatchedShow show)
    {
        var watched = show.Seasons.Select(s => s.Id).ToList();
        var others = await context.Set<Season>()
            .AsNoTracking()
            .Where(s => s.TvShowId == show.ShowId && s.SeasonNumber != OverlayAudioLanguages.SpecialsSeasonNumber && !watched.Contains(s.Id))
            .Select(s => new SeriesSeason(s.Id, s.SeasonNumber))
            .ToListAsync();

        return others.Count > 0 && OverlayAudioLanguages.Series(await SeasonTracksAsync(context, others)).Show;
    }

    private static async Task<List<SeriesAudioTrack>> SeasonTracksAsync(VoraDbContext context, IReadOnlyCollection<SeriesSeason> seasons)
    {
        if (seasons.Count == 0) return [];

        var seasonIds = seasons.Select(s => s.Id).ToList();
        var seasonNumbers = seasons.ToDictionary(s => s.Id, s => s.SeasonNumber);
        var tracks = await (
                from episode in context.Set<Episode>().AsNoTracking()
                where episode.MissingSince == null && seasonIds.Contains(episode.SeasonId)
                from part in episode.MediaParts
                from track in part.AudioTracks
                select new { episode.SeasonId, EpisodeId = episode.Id, track.Language, track.Title })
            .ToListAsync();

        return tracks
            .Select(t => new SeriesAudioTrack(t.SeasonId, seasonNumbers[t.SeasonId], t.EpisodeId, t.Language, t.Title))
            .ToList();
    }

    private sealed record SeriesSeason(Guid Id, int SeasonNumber);

    private sealed record WatchedShow(Guid ShowId, IReadOnlyList<SeriesSeason> Seasons, IReadOnlySet<Guid> SeasonPosters, bool ShowPoster, SeriesMultiAudio Before);
}

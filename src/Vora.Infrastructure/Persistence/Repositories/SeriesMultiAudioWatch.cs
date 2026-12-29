using Microsoft.EntityFrameworkCore;
using Vora.Application.Posters;
using Vora.Domain.Entities.Media;

namespace Vora.Infrastructure.Persistence.Repositories;

internal sealed class SeriesMultiAudioWatch
{
    private readonly VoraDbContext _context;
    private readonly List<WatchedShow> _shows;
    private readonly List<(Guid ShowId, Guid PosterId)> _undrawn;

    private SeriesMultiAudioWatch(VoraDbContext context, List<WatchedShow> shows, List<(Guid ShowId, Guid PosterId)> undrawn)
    {
        _context = context;
        _shows = shows;
        _undrawn = undrawn;
    }

    public static Task<SeriesMultiAudioWatch> StartAsync(VoraDbContext context, IReadOnlyCollection<Guid> seasonIds, SeriesCanvases canvases) =>
        StartAsync(context, seasonIds, _ => Task.FromResult(canvases));

    public static Task<SeriesMultiAudioWatch> StartAsync(VoraDbContext context, IReadOnlyCollection<Guid> seasonIds, ISeriesMultiAudioCanvases canvases) =>
        StartAsync(context, seasonIds, canvases.InLibraryAsync);

    private static async Task<SeriesMultiAudioWatch> StartAsync(VoraDbContext context, IReadOnlyCollection<Guid> seasonIds, Func<Guid, Task<SeriesCanvases>> canvasesIn)
    {
        var shows = new List<WatchedShow>();
        var undrawn = new List<(Guid ShowId, Guid PosterId)>();
        if (seasonIds.Count == 0) return new SeriesMultiAudioWatch(context, shows, undrawn);

        var seasons = await context.Set<Season>()
            .AsNoTracking()
            .Where(s => seasonIds.Contains(s.Id))
            .Select(s => new
            {
                Season = new SeriesSeason(s.Id, s.SeasonNumber),
                s.TvShowId,
                s.LibraryId,
                SeasonStamped = s.LastOverlayGeneratedAt != null,
                ShowStamped = s.TvShow.LastOverlayGeneratedAt != null,
            })
            .ToListAsync();

        var watched = new List<(Guid ShowId, List<SeriesSeason> Seasons, HashSet<Guid> SeasonPosters, bool ShowPoster)>();
        foreach (var show in seasons.GroupBy(s => (s.TvShowId, s.LibraryId)))
        {
            var canvases = await canvasesIn(show.Key.LibraryId);
            var seasonPosters = canvases.Seasons ? show.ToList() : [];
            var showPoster = canvases.Shows
                && show.Any(s => OverlayAudioLanguages.IsRegularSeason(s.Season.SeasonNumber));
            var showStamped = show.Any(s => s.ShowStamped);

            undrawn.AddRange(seasonPosters.Where(s => !s.SeasonStamped).Select(s => (show.Key.TvShowId, s.Season.Id)));
            if (showPoster && !showStamped) undrawn.Add((show.Key.TvShowId, show.Key.TvShowId));

            var drawnSeasons = seasonPosters.Where(s => s.SeasonStamped).Select(s => s.Season.Id).ToHashSet();
            var drawnShow = showPoster && showStamped;
            if (drawnSeasons.Count == 0 && !drawnShow) continue;

            watched.Add((show.Key.TvShowId, show.Select(s => s.Season).ToList(), drawnSeasons, drawnShow));
        }
        if (watched.Count == 0) return new SeriesMultiAudioWatch(context, shows, undrawn);

        var before = (await SeasonTracksAsync(context, watched.SelectMany(show => show.Seasons).ToList())).ToLookup(track => track.SeasonId);
        shows.AddRange(watched.Select(show => new WatchedShow(show.ShowId, show.Seasons, show.SeasonPosters, show.ShowPoster, VerdictOf(show.Seasons, before))));

        return new SeriesMultiAudioWatch(context, shows, undrawn);
    }

    public async Task<IReadOnlyList<Guid>> MarkChangedPostersAsync()
    {
        var changed = await PostersWhoseVerdictChangedAsync();
        changed.AddRange(_undrawn);
        if (changed.Count == 0) return [];

        var candidates = changed.Select(c => c.PosterId).Distinct().ToList();
        var stamped = (await _context.MediaItems
            .AsNoTracking()
            .Where(m => candidates.Contains(m.Id) && m.LastOverlayGeneratedAt != null)
            .Select(m => m.Id)
            .ToListAsync()).ToHashSet();
        if (stamped.Count == 0) return [];

        await ClearOverlayStampsAsync(_context, stamped);
        return changed.Where(c => stamped.Contains(c.PosterId)).Select(c => c.ShowId).Distinct().ToList();
    }

    private async Task<List<(Guid ShowId, Guid PosterId)>> PostersWhoseVerdictChangedAsync()
    {
        if (_shows.Count == 0) return [];

        var tracks = (await SeasonTracksAsync(_context, _shows.SelectMany(show => show.Seasons).ToList())).ToLookup(track => track.SeasonId);
        var verdicts = _shows.Select(show => (Show: show, After: VerdictOf(show.Seasons, tracks))).ToList();
        var showsFlipped = verdicts
            .Where(verdict => verdict.Show.ShowPoster && verdict.Show.Before.Show != verdict.After.Show)
            .Select(verdict => verdict.Show)
            .ToList();
        var taggedByOtherSeasons = await ShowsTaggedByOtherSeasonsAsync(_context, showsFlipped);

        var changed = new List<(Guid ShowId, Guid PosterId)>();
        foreach (var (show, after) in verdicts)
        {
            changed.AddRange(show.Before.PostersThatDiffer(after, show.ShowId).Where(show.SeasonPosters.Contains).Select(poster => (show.ShowId, poster)));
            if (showsFlipped.Contains(show) && !taggedByOtherSeasons.Contains(show.ShowId)) changed.Add((show.ShowId, show.ShowId));
        }
        return changed;
    }

    private static SeriesMultiAudio VerdictOf(IEnumerable<SeriesSeason> seasons, ILookup<Guid, SeriesAudioTrack> tracks) =>
        OverlayAudioLanguages.Series(seasons.SelectMany(season => tracks[season.Id]));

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

    private static async Task<HashSet<Guid>> ShowsTaggedByOtherSeasonsAsync(VoraDbContext context, IReadOnlyCollection<WatchedShow> shows)
    {
        if (shows.Count == 0) return [];

        var showIds = shows.Select(show => show.ShowId).ToList();
        var watched = shows.SelectMany(show => show.Seasons).Select(season => season.Id).ToList();
        var others = await context.Set<Season>()
            .AsNoTracking()
            .Where(s => showIds.Contains(s.TvShowId) && s.SeasonNumber != OverlayAudioLanguages.SpecialsSeasonNumber && !watched.Contains(s.Id))
            .Select(s => new { Season = new SeriesSeason(s.Id, s.SeasonNumber), s.TvShowId })
            .ToListAsync();
        if (others.Count == 0) return [];

        var tracks = (await SeasonTracksAsync(context, others.Select(other => other.Season).ToList())).ToLookup(track => track.SeasonId);
        return others
            .GroupBy(other => other.TvShowId)
            .Where(show => VerdictOf(show.Select(other => other.Season), tracks).Show)
            .Select(show => show.Key)
            .ToHashSet();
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

using Microsoft.EntityFrameworkCore;
using Vora.Application.Posters;
using Vora.Domain.Entities.Media;

namespace Vora.Infrastructure.Persistence.Repositories;

internal sealed class SeriesMultiAudioWatch
{
    private readonly VoraDbContext _context;
    private readonly Dictionary<Guid, SeriesMultiAudio> _before;

    private SeriesMultiAudioWatch(VoraDbContext context, Dictionary<Guid, SeriesMultiAudio> before)
    {
        _context = context;
        _before = before;
    }

    public static async Task<SeriesMultiAudioWatch> StartAsync(VoraDbContext context, IReadOnlyCollection<Guid> seasonIds)
    {
        var before = new Dictionary<Guid, SeriesMultiAudio>();
        if (seasonIds.Count == 0) return new SeriesMultiAudioWatch(context, before);

        var showIds = await context.Set<Season>()
            .AsNoTracking()
            .Where(s => seasonIds.Contains(s.Id))
            .Select(s => s.TvShowId)
            .Distinct()
            .ToListAsync();
        foreach (var showId in showIds)
        {
            before[showId] = OverlayAudioLanguages.Series(await TracksAsync(context, showId));
        }

        return new SeriesMultiAudioWatch(context, before);
    }

    public async Task<bool> MarkChangedPostersAsync()
    {
        var changed = new List<Guid>();
        foreach (var (showId, before) in _before)
        {
            var after = OverlayAudioLanguages.Series(await TracksAsync(_context, showId));
            changed.AddRange(before.PostersThatDiffer(after, showId));
        }

        await ClearOverlayStampsAsync(_context, changed);
        return changed.Count > 0;
    }

    public static async Task ClearOverlayStampsAsync(VoraDbContext context, IReadOnlyCollection<Guid> mediaItemIds)
    {
        if (mediaItemIds.Count == 0) return;

        var stamped = await context.MediaItems
            .Where(m => mediaItemIds.Contains(m.Id) && m.LastOverlayGeneratedAt != null)
            .ToListAsync();
        if (stamped.Count == 0) return;

        foreach (var poster in stamped) poster.LastOverlayGeneratedAt = null;
        await context.SaveChangesAsync();
    }

    public static async Task<List<SeriesAudioTrack>> TracksAsync(VoraDbContext context, Guid showOrSeasonId)
    {
        var seasons = await context.Set<Season>()
            .AsNoTracking()
            .Where(s => s.Id == showOrSeasonId || s.TvShowId == showOrSeasonId)
            .Select(s => new { s.Id, s.SeasonNumber })
            .ToListAsync();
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
}

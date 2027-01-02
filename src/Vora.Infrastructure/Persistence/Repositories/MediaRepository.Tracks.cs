using Microsoft.EntityFrameworkCore;
using Vora.Application.Posters;
using Vora.Domain.Entities.Media;

namespace Vora.Infrastructure.Persistence.Repositories;

public partial class MediaRepository
{
    public async Task<IReadOnlyList<Guid>> SyncMediaTracksAsync(Guid mediaPartId, List<MediaVideoTrack> incomingVideo, List<MediaAudioTrack> incomingAudio, List<MediaSubtitleTrack> incomingSubtitles, SeriesCanvases canvases)
    {
        var existingVideo = await _context.MediaVideoTracks.Where(t => t.MediaPartId == mediaPartId).ToListAsync();
        var existingAudio = await _context.MediaAudioTracks.Where(t => t.MediaPartId == mediaPartId).ToListAsync();
        var existingSubs = await _context.MediaSubtitleTracks
            .Where(t => t.MediaPartId == mediaPartId && t.ExternalFilePath == null)
            .ToListAsync();

        var spokenChanged = canvases.Any && !OverlayAudioLanguages.Spoken(existingAudio.Select(a => (a.Language, a.Title)))
            .SetEquals(OverlayAudioLanguages.Spoken(incomingAudio.Select(a => (a.Language, a.Title))));
        var watch = await SeriesMultiAudioWatch.StartAsync(_context, spokenChanged
            ? await _context.Set<Episode>()
                .AsNoTracking()
                .Where(e => e.MissingSince == null && e.MediaParts.Any(p => p.Id == mediaPartId))
                .Select(e => e.SeasonId)
                .ToListAsync()
            : [], canvases);

        var inVideoIdx = incomingVideo.Select(v => v.StreamIndex).ToHashSet();
        var inAudioIdx = incomingAudio.Select(a => a.StreamIndex).ToHashSet();
        var inSubIdx = incomingSubtitles.Select(s => s.StreamIndex).ToHashSet();

        _context.MediaVideoTracks.RemoveRange(existingVideo.Where(v => !inVideoIdx.Contains(v.StreamIndex)));
        _context.MediaAudioTracks.RemoveRange(existingAudio.Where(a => !inAudioIdx.Contains(a.StreamIndex)));
        _context.MediaSubtitleTracks.RemoveRange(existingSubs.Where(s => !inSubIdx.Contains(s.StreamIndex)));

        var existingVideoByIdx = existingVideo.ToDictionary(v => v.StreamIndex);
        foreach (var inc in incomingVideo)
        {
            if (existingVideoByIdx.TryGetValue(inc.StreamIndex, out var ex))
            {
                ex.Codec = inc.Codec; ex.Profile = inc.Profile; ex.HdrType = inc.HdrType; ex.DolbyVisionProfile = inc.DolbyVisionProfile; ex.CodecTag = inc.CodecTag;
                ex.BitDepth = inc.BitDepth; ex.Bitrate = inc.Bitrate; ex.IsDefault = inc.IsDefault;
                ex.Width = inc.Width; ex.Height = inc.Height; ex.Rotation = inc.Rotation; ex.FrameRate = inc.FrameRate;
            }
            else
            {
                inc.MediaPartId = mediaPartId;
                await _context.MediaVideoTracks.AddAsync(inc);
            }
        }

        var existingAudioByIdx = existingAudio.ToDictionary(a => a.StreamIndex);
        foreach (var inc in incomingAudio)
        {
            if (existingAudioByIdx.TryGetValue(inc.StreamIndex, out var ex))
            {
                ex.Codec = inc.Codec; ex.Language = inc.Language; ex.Channels = inc.Channels;
                ex.Title = inc.Title; ex.IsDefault = inc.IsDefault;
            }
            else
            {
                inc.MediaPartId = mediaPartId;
                await _context.MediaAudioTracks.AddAsync(inc);
            }
        }

        var existingSubsByIdx = existingSubs.ToDictionary(s => s.StreamIndex);
        foreach (var inc in incomingSubtitles)
        {
            if (existingSubsByIdx.TryGetValue(inc.StreamIndex, out var ex))
            {
                ex.Codec = inc.Codec; ex.Language = inc.Language; ex.Title = inc.Title;
                ex.IsDefault = inc.IsDefault; ex.IsForced = inc.IsForced; ex.IsHearingImpaired = inc.IsHearingImpaired;
            }
            else
            {
                inc.MediaPartId = mediaPartId;
                await _context.MediaSubtitleTracks.AddAsync(inc);
            }
        }

        await _context.SaveChangesAsync();
        return await watch.MarkChangedPostersAsync();
    }

    // Sidecars reconcile by path, not by stream index, and are kept entirely
    // separate from the ffprobe sync above: an ffprobe pass knows nothing about
    // files beside the video, so letting it reconcile them would delete them all.
    public async Task SyncExternalSubtitleTracksAsync(Guid mediaPartId, List<MediaSubtitleTrack> incomingExternal)
    {
        var existing = await _context.MediaSubtitleTracks
            .Where(t => t.MediaPartId == mediaPartId && t.ExternalFilePath != null && !t.IsDownloaded)
            .ToListAsync();

        var incomingByPath = incomingExternal
            .Where(t => t.ExternalFilePath != null)
            .GroupBy(t => t.ExternalFilePath!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        _context.MediaSubtitleTracks.RemoveRange(
            existing.Where(t => !incomingByPath.ContainsKey(t.ExternalFilePath!)));

        var existingByPath = existing
            .GroupBy(t => t.ExternalFilePath!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var (path, inc) in incomingByPath)
        {
            if (existingByPath.TryGetValue(path, out var ex))
            {
                ex.Codec = inc.Codec; ex.Language = inc.Language; ex.Title = inc.Title;
                ex.IsDefault = inc.IsDefault; ex.IsForced = inc.IsForced; ex.IsHearingImpaired = inc.IsHearingImpaired;
            }
            else
            {
                inc.MediaPartId = mediaPartId;
                await _context.MediaSubtitleTracks.AddAsync(inc);
            }
        }

        await _context.SaveChangesAsync();
    }
}

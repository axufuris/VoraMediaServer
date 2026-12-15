using System.Globalization;
using Vora.Plugins.Dtos;

namespace Vora.Plugins.Providers.TheIntroDb;

public static class TheIntroDbRequests
{
    public static string? MediaAddress(MarkerLookupQuery query)
    {
        var identity = Identity(query);
        if (identity == null) return null;
        var parts = new List<string> { identity };
        if (query.IsEpisode)
        {
            if (query.Season is not { } season || query.Episode is not { } episode) return null;
            parts.Add($"season={season.ToString(CultureInfo.InvariantCulture)}");
            parts.Add($"episode={episode.ToString(CultureInfo.InvariantCulture)}");
            if (identity.StartsWith("tvdb_id=", StringComparison.Ordinal) && Number(query.EpisodeIds?.TvdbId) is { } episodeId)
            {
                parts.Add($"tvdb_episode_id={episodeId.ToString(CultureInfo.InvariantCulture)}");
            }
        }
        if (DurationMs(query.Duration) is { } durationMs)
        {
            parts.Add($"duration_ms={durationMs.ToString(CultureInfo.InvariantCulture)}");
        }
        parts.Add("details=true");
        return "media?" + string.Join("&", parts);
    }

    public static IReadOnlyList<OnlineSegment> Segments(TheIntroDbMediaResponse? response, double minimumConfidencePercent)
    {
        if (response == null) return Array.Empty<OnlineSegment>();

        var segments = new List<OnlineSegment>();
        Add(segments, OnlineSegmentType.Intro, response.Intro, minimumConfidencePercent);
        Add(segments, OnlineSegmentType.Recap, response.Recap, minimumConfidencePercent);
        Add(segments, OnlineSegmentType.Credits, response.Credits, minimumConfidencePercent);
        Add(segments, OnlineSegmentType.Preview, response.Preview, minimumConfidencePercent);
        return segments;
    }

    public static TheIntroDbSubmission? Submission(MarkerShareRequest request)
    {
        var media = request.Media;
        var tvdb = Number(media.ExternalIds.TvdbId);
        var tmdb = Number(media.ExternalIds.TmdbId);
        var imdb = string.IsNullOrWhiteSpace(media.ExternalIds.ImdbId) ? null : media.ExternalIds.ImdbId.Trim();
        if (tvdb == null && tmdb == null && imdb == null) return null;
        if (media.IsEpisode && (media.Season == null || media.Episode == null)) return null;

        if (media.IsEpisode && (media.Numbering == EpisodeNumbering.Tmdb ? tmdb : tvdb) == null) return null;

        var useTmdb = tmdb != null && (tvdb == null || media.Numbering == EpisodeNumbering.Tmdb || !media.IsEpisode);
        var submission = new TheIntroDbSubmission
        {
            Type = media.IsEpisode ? "tv" : "movie",
            Segment = SegmentName(request.Segment.Type),
            TmdbId = useTmdb ? tmdb : null,
            TvdbId = useTmdb ? null : tvdb,
            ImdbId = tvdb == null && tmdb == null ? imdb : null,
            Season = media.IsEpisode ? media.Season : null,
            Episode = media.IsEpisode ? media.Episode : null,
            TvdbEpisodeId = media.IsEpisode && !useTmdb && tvdb != null ? Number(media.EpisodeIds?.TvdbId) : null,
            VideoDurationMs = DurationMs(media.Duration),
            StartMs = StartsAtBeginning(request.Segment) ? null : Milliseconds(request.Segment.Start),
            EndMs = Milliseconds(request.Segment.End),
        };

        if (submission.EndMs is { } end && submission.StartMs is { } start && end <= start) return null;
        if (submission.EndMs == null && request.Segment.Type is OnlineSegmentType.Intro or OnlineSegmentType.Recap) return null;
        return submission;
    }

    private static string? Identity(MarkerLookupQuery query)
    {
        var tvdb = Number(query.ExternalIds.TvdbId);
        var tmdb = Number(query.ExternalIds.TmdbId);
        if (tmdb is { } tmdbId && (!query.IsEpisode || query.Numbering == EpisodeNumbering.Tmdb || tvdb == null))
        {
            return $"tmdb_id={tmdbId.ToString(CultureInfo.InvariantCulture)}";
        }
        if (tvdb is { } tvdbId) return $"tvdb_id={tvdbId.ToString(CultureInfo.InvariantCulture)}";
        if (!string.IsNullOrWhiteSpace(query.ExternalIds.ImdbId)) return $"imdb_id={Uri.EscapeDataString(query.ExternalIds.ImdbId.Trim())}";
        return null;
    }

    private static void Add(List<OnlineSegment> into, OnlineSegmentType type, List<TheIntroDbSegment>? candidates, double minimumConfidencePercent)
    {
        if (candidates == null) return;
        var endRequired = type is OnlineSegmentType.Intro or OnlineSegmentType.Recap;

        foreach (var candidate in candidates)
        {
            if (!MeetsConfidence(candidate.Confidence, minimumConfidencePercent)) continue;
            var start = candidate.StartMs is { } s && s > 0 ? TimeSpan.FromMilliseconds(s) : (TimeSpan?)null;
            var end = candidate.EndMs is { } e && e > 0 ? TimeSpan.FromMilliseconds(e) : (TimeSpan?)null;
            if (endRequired && end == null) continue;
            if (start == null && end == null) continue;
            if (end != null && end <= (start ?? TimeSpan.Zero)) continue;

            into.Add(new OnlineSegment { Type = type, Start = start, End = end });
            return;
        }
    }

    private static bool MeetsConfidence(double? confidence, double minimumPercent)
    {
        if (minimumPercent <= 0 || confidence == null) return true;
        var percent = confidence.Value <= 1 ? confidence.Value * 100 : confidence.Value;
        return percent >= minimumPercent;
    }

    private static bool StartsAtBeginning(OnlineSegment segment) =>
        segment.Type is OnlineSegmentType.Intro or OnlineSegmentType.Recap && (segment.Start ?? TimeSpan.Zero) < TimeSpan.FromSeconds(1);

    private static string SegmentName(OnlineSegmentType type) => type switch
    {
        OnlineSegmentType.Recap => "recap",
        OnlineSegmentType.Credits => "credits",
        OnlineSegmentType.Preview => "preview",
        _ => "intro",
    };

    private static long? Number(string? value) =>
        long.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0 ? parsed : null;

    private static long? Milliseconds(TimeSpan? value) => value is { } v ? (long)Math.Round(v.TotalMilliseconds) : null;

    private static long? DurationMs(TimeSpan? value) => value is { } v && v > TimeSpan.Zero ? (long)Math.Round(v.TotalMilliseconds) : null;
}

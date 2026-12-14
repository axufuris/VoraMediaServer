using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;

namespace Vora.Application.Analysis.OnlineMarkers;

public static class OnlineMarkerMerge
{
    public static MarkerType TypeOf(OnlineSegmentType type) => type switch
    {
        OnlineSegmentType.Recap => MarkerType.Recap,
        OnlineSegmentType.Credits => MarkerType.Credits,
        OnlineSegmentType.Preview => MarkerType.Preview,
        _ => MarkerType.Intro,
    };

    public static OnlineSegmentType? SegmentOf(MarkerType type) => type switch
    {
        MarkerType.Intro => OnlineSegmentType.Intro,
        MarkerType.Recap => OnlineSegmentType.Recap,
        MarkerType.Credits => OnlineSegmentType.Credits,
        MarkerType.Preview => OnlineSegmentType.Preview,
        _ => null,
    };

    public static List<MediaItemMarker> FromSegments(IEnumerable<OnlineSegment> segments, TimeSpan? duration)
    {
        var markers = new List<MediaItemMarker>();
        foreach (var segment in segments)
        {
            var type = TypeOf(segment.Type);
            if (markers.Any(m => m.Type == type)) continue;

            var start = segment.Start ?? TimeSpan.Zero;
            var end = segment.End ?? duration;
            if (end is not { } stop) continue;
            if (duration is { } length && length > TimeSpan.Zero)
            {
                if (start >= length) continue;
                if (stop > length) stop = length;
            }
            if (stop <= start) continue;

            markers.Add(new MediaItemMarker { Type = type, Start = start, End = stop, Order = 0, Origin = MarkerOrigin.Online });
        }
        return markers;
    }

    public static List<MediaItemMarker> WithOnline(IReadOnlyList<MediaItemMarker> stored, IReadOnlyList<MediaItemMarker> online)
    {
        var handEdited = stored.Where(m => m.Origin == MarkerOrigin.Manual).ToList();
        var handEditedTypes = handEdited.Select(m => m.Type).ToHashSet();
        var onlineKept = online.Where(m => !handEditedTypes.Contains(m.Type)).ToList();
        var takenTypes = handEditedTypes.Concat(onlineKept.Select(m => m.Type)).ToHashSet();

        var detected = stored
            .Where(m => m.Origin == MarkerOrigin.Detected && !takenTypes.Contains(m.Type))
            .ToList();

        return Ordered(handEdited.Concat(onlineKept).Concat(detected));
    }

    public static List<MediaItemMarker> WithDetected(IReadOnlyList<MediaItemMarker> stored, IReadOnlyList<MediaItemMarker> detected, bool keepOnline)
    {
        if (!keepOnline) return Ordered(detected);
        var kept = stored.Where(m => m.Origin == MarkerOrigin.Online).ToList();
        var keptTypes = kept.Select(m => m.Type).ToHashSet();
        return Ordered(kept.Concat(detected.Where(m => !keptTypes.Contains(m.Type))));
    }

    public static bool Has(IEnumerable<MediaItemMarker> markers, MarkerType type, MarkerOrigin origin) =>
        markers.Any(m => m.Type == type && m.Origin == origin);

    private static List<MediaItemMarker> Ordered(IEnumerable<MediaItemMarker> markers) =>
        markers.OrderBy(m => m.Start).ThenBy(m => m.Type).ToList();
}

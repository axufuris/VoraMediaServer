using Vora.Application.Analysis.OnlineMarkers;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;

namespace Vora.Application.Tests.Analysis.OnlineMarkers;

public class OnlineMarkerMergeTests
{
    private static MediaItemMarker Marker(MarkerType type, double start, double end, MarkerOrigin origin) =>
        new() { Type = type, Start = TimeSpan.FromSeconds(start), End = TimeSpan.FromSeconds(end), Origin = origin };

    [Fact]
    public void Open_segments_run_from_the_start_or_to_the_end_of_the_file()
    {
        var markers = OnlineMarkerMerge.FromSegments(new[]
        {
            new OnlineSegment { Type = OnlineSegmentType.Intro, End = TimeSpan.FromSeconds(60) },
            new OnlineSegment { Type = OnlineSegmentType.Credits, Start = TimeSpan.FromSeconds(2500) },
            new OnlineSegment { Type = OnlineSegmentType.Preview, Start = TimeSpan.FromSeconds(2700), End = TimeSpan.FromSeconds(4000) },
        }, TimeSpan.FromSeconds(2800));

        markers.Select(m => (m.Type, m.Start.TotalSeconds, m.End.TotalSeconds, m.Origin)).Should().Equal(
            (MarkerType.Intro, 0d, 60d, MarkerOrigin.Online),
            (MarkerType.Credits, 2500d, 2800d, MarkerOrigin.Online),
            (MarkerType.Preview, 2700d, 2800d, MarkerOrigin.Online));
    }

    [Fact]
    public void Credits_with_no_end_are_dropped_when_the_length_is_unknown()
    {
        OnlineMarkerMerge.FromSegments(new[] { new OnlineSegment { Type = OnlineSegmentType.Credits, Start = TimeSpan.FromSeconds(2500) } }, null)
            .Should().BeEmpty();
    }

    [Fact]
    public void Online_markers_replace_detected_ones_of_their_kind_and_keep_earlier_online_kinds_the_answer_leaves_out()
    {
        var stored = new List<MediaItemMarker>
        {
            Marker(MarkerType.Intro, 0, 40, MarkerOrigin.Detected),
            Marker(MarkerType.Credits, 2400, 2800, MarkerOrigin.Detected),
            Marker(MarkerType.CreditsScene, 2600, 2650, MarkerOrigin.Detected),
            Marker(MarkerType.Preview, 2750, 2800, MarkerOrigin.Online),
        };
        var online = new List<MediaItemMarker> { Marker(MarkerType.Intro, 0, 62, MarkerOrigin.Online) };

        var merged = OnlineMarkerMerge.WithOnline(stored, online);

        merged.Select(m => (m.Type, m.End.TotalSeconds, m.Origin)).Should().Equal(
            (MarkerType.Intro, 62d, MarkerOrigin.Online),
            (MarkerType.Credits, 2800d, MarkerOrigin.Detected),
            (MarkerType.CreditsScene, 2650d, MarkerOrigin.Detected),
            (MarkerType.Preview, 2800d, MarkerOrigin.Online));
    }

    [Fact]
    public void A_hand_edited_marker_is_never_replaced_by_an_online_one()
    {
        var stored = new List<MediaItemMarker> { Marker(MarkerType.Intro, 5, 45, MarkerOrigin.Manual) };
        var online = new List<MediaItemMarker> { Marker(MarkerType.Intro, 0, 62, MarkerOrigin.Online), Marker(MarkerType.Credits, 2500, 2800, MarkerOrigin.Online) };

        var merged = OnlineMarkerMerge.WithOnline(stored, online);

        merged.Select(m => (m.Type, m.Origin)).Should().Equal((MarkerType.Intro, MarkerOrigin.Manual), (MarkerType.Credits, MarkerOrigin.Online));
    }

    [Fact]
    public void Detection_fills_only_the_kinds_online_markers_left_open()
    {
        var stored = new List<MediaItemMarker> { Marker(MarkerType.Intro, 0, 62, MarkerOrigin.Online) };
        var detected = new List<MediaItemMarker>
        {
            Marker(MarkerType.Intro, 0, 40, MarkerOrigin.Detected),
            Marker(MarkerType.Credits, 2400, 2800, MarkerOrigin.Detected),
        };

        OnlineMarkerMerge.WithDetected(stored, detected, keepOnline: true).Select(m => (m.Type, m.Origin)).Should().Equal(
            (MarkerType.Intro, MarkerOrigin.Online),
            (MarkerType.Credits, MarkerOrigin.Detected));
        OnlineMarkerMerge.WithDetected(stored, detected, keepOnline: false).Select(m => (m.Type, m.Origin)).Should().Equal(
            (MarkerType.Intro, MarkerOrigin.Detected),
            (MarkerType.Credits, MarkerOrigin.Detected));
    }
}

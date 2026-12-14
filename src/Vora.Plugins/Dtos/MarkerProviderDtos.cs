namespace Vora.Plugins.Dtos;

public enum OnlineSegmentType
{
    Intro,
    Recap,
    Credits,
    Preview
}

public enum MarkerLookupStatus
{
    Found,
    NotFound,
    Unavailable
}

public enum MarkerSharing
{
    Off,
    HandEdited,
    HandEditedAndDetected
}

public class MarkerLookupQuery
{
    public bool IsEpisode { get; set; }
    public string? TmdbId { get; set; }
    public string? TvdbId { get; set; }
    public string? ImdbId { get; set; }
    public string? TvdbEpisodeId { get; set; }
    public bool PreferTmdbNumbering { get; set; }
    public int? Season { get; set; }
    public int? Episode { get; set; }
    public TimeSpan? Duration { get; set; }
}

public class OnlineSegment
{
    public OnlineSegmentType Type { get; set; }
    public TimeSpan? Start { get; set; }
    public TimeSpan? End { get; set; }
}

public class MarkerLookupResult
{
    public MarkerLookupStatus Status { get; set; }
    public IReadOnlyList<OnlineSegment> Segments { get; set; } = Array.Empty<OnlineSegment>();

    public static MarkerLookupResult NotFound() => new() { Status = MarkerLookupStatus.NotFound };
    public static MarkerLookupResult Unavailable() => new() { Status = MarkerLookupStatus.Unavailable };
    public static MarkerLookupResult Found(IReadOnlyList<OnlineSegment> segments) =>
        new() { Status = segments.Count > 0 ? MarkerLookupStatus.Found : MarkerLookupStatus.NotFound, Segments = segments };
}

public class MarkerShareRequest
{
    public MarkerLookupQuery Media { get; set; } = new();
    public OnlineSegment Segment { get; set; } = new();
}

public enum MarkerShareStatus
{
    Shared,
    Refused,
    Unavailable
}

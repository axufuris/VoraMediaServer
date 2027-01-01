using Vora.Application.Books.Stats;

namespace Vora.Application.Books.Activity;

public sealed class ReadingNowVM
{
    public Guid ItemId { get; set; }
    public ReadingKind Kind { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Detail { get; set; }
    public string? CoverUrl { get; set; }
    public Guid ProfileId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string? ClientName { get; set; }
    public string? DeviceName { get; set; }
    public double Progress { get; set; }
    public int? Page { get; set; }
    public int? PageCount { get; set; }
    public string? Chapter { get; set; }
    public double? PositionSeconds { get; set; }
    public double? LengthSeconds { get; set; }
    public double? PlaybackSpeed { get; set; }
    public bool IsReadAlong { get; set; }
    public string? Voice { get; set; }
    public DateTime LastActiveAt { get; set; }
}

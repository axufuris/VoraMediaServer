namespace Vora.Application.Posters;

public sealed record PosterOverlayWrite(Guid MediaItemId, PosterOverlayState Loaded, PosterOverlayState Drawn);

public sealed record PosterOverlayRevert(Guid MediaItemId, PosterOverlayState Loaded);

public sealed record PosterOverlayState(string? PosterUrl, string? OriginalPosterUrl, DateTime? LastOverlayGeneratedAt, int? OverlayLayoutVersion)
{
    public bool HasOverlay => !string.IsNullOrEmpty(OriginalPosterUrl) && !string.Equals(PosterUrl, OriginalPosterUrl, StringComparison.Ordinal);

    public static PosterOverlayState Of(Vora.Domain.Entities.Media.MediaItem item) =>
        new(item.PosterUrl, item.OriginalPosterUrl, item.LastOverlayGeneratedAt, item.OverlayLayoutVersion);

    public static DateTime StampNow()
    {
        var now = DateTime.UtcNow;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
    }
}

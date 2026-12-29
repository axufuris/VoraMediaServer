namespace Vora.Application.Posters;

public sealed record PosterOverlayWrite(Guid MediaItemId, PosterOverlayState Loaded, PosterOverlayState Drawn, int LayoutVersion);

public sealed record PosterOverlayRevert(Guid MediaItemId, PosterOverlayState Loaded, bool ClearBackground);

public sealed record PosterOverlayState(string? PosterUrl, string? OriginalPosterUrl, DateTime? LastOverlayGeneratedAt)
{
    public static PosterOverlayState Of(Vora.Domain.Entities.Media.MediaItem item) => new(item.PosterUrl, item.OriginalPosterUrl, item.LastOverlayGeneratedAt);

    public static DateTime StampNow()
    {
        var now = DateTime.UtcNow;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
    }
}

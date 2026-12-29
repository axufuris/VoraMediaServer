namespace Vora.Application.Posters;

public sealed record PosterOverlayWrite(Guid MediaItemId, PosterOverlayState Loaded, PosterOverlayState Drawn);

public sealed record PosterOverlayRevert(Guid MediaItemId, PosterOverlayState Loaded);

public sealed record PendingOverlay(Guid Id, string Title, PosterOverlayState Loaded);

public sealed record PosterOverlayState(string? PosterUrl, string? OriginalPosterUrl, DateTime? LastOverlayGeneratedAt, int? OverlayLayoutVersion)
{
    public const int MarkedStaleLayoutVersion = -1;

    public bool HasOverlay => !string.IsNullOrEmpty(OriginalPosterUrl) && !string.Equals(PosterUrl, OriginalPosterUrl, StringComparison.Ordinal) && OverlayAddress.Is(PosterUrl);

    public static PosterOverlayState Of(Vora.Domain.Entities.Media.MediaItem item) =>
        new(item.PosterUrl, item.OriginalPosterUrl, item.LastOverlayGeneratedAt, item.OverlayLayoutVersion);

    public static DateTime StampNow()
    {
        var now = DateTime.UtcNow;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
    }
}

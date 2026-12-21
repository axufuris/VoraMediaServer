using Vora.Domain.Entities.Media;

namespace Vora.Application.Media;

public static class MeasuredLength
{
    public static bool IsKnown(MediaItem item) =>
        item.MediaParts.Any(part => part.Duration is { } length && length > TimeSpan.Zero);
}

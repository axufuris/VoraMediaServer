using Vora.Application.Media;
using Vora.Domain.Entities.Media;

namespace Vora.Application.Analysis;

public static class PartTimeline
{
    public static readonly TimeSpan DurationTolerance = TimeSpan.FromMilliseconds(100);

    public static bool Unchanged(MediaPart part, TimeSpan? probedDuration, IEnumerable<MediaVideoTrack> probedVideo)
    {
        if (part.Duration is not { } known || probedDuration is not { } probed) return false;
        if ((probed - known).Duration() > DurationTolerance) return false;

        var knownPicture = CoverImageTracks.MainVideoTrack(part.VideoTracks);
        var probedPicture = CoverImageTracks.MainVideoTrack(probedVideo);
        return SameWhereKnown(knownPicture?.Width, probedPicture?.Width)
            && SameWhereKnown(knownPicture?.Height, probedPicture?.Height);
    }

    private static bool SameWhereKnown(int? known, int? probed) => known == null || probed == null || known == probed;
}

using Vora.Application.Analysis.Results;
using Vora.Application.Streaming.Dtos;

namespace Vora.Application.Streaming;

public sealed record VideoTrackGeometry(Guid TrackId, int? Width, int? Height, double? FrameRate, string? HdrType, int? DolbyVisionProfile = null);

public static class VideoTrackGeometryFill
{
    public static bool IsMissing(MediaPartStreamInfoDto part) =>
        !string.IsNullOrWhiteSpace(part.FilePath) && part.VideoTracks.Any(track => track.Width is null || track.Height is null || LacksDolbyVisionProfile(track));

    public static List<VideoTrackGeometry> Apply(MediaPartStreamInfoDto part, IReadOnlyList<VideoStreamFacts> facts)
    {
        var updates = new List<VideoTrackGeometry>();
        foreach (var track in part.VideoTracks)
        {
            var fact = facts.FirstOrDefault(f => f.StreamIndex == track.StreamIndex);
            if (fact is null || fact.Width is null || fact.Height is null) continue;

            track.Width = fact.Width;
            track.Height = fact.Height;
            track.FrameRate = fact.FrameRate;
            if (DynamicRange.HasNoKnownBaseLayer(track.HdrType)) track.HdrType = fact.HdrType;
            if (DynamicRange.IsDolbyVision(track.HdrType)) track.DolbyVisionProfile = fact.DolbyVisionProfile ?? track.DolbyVisionProfile;
            updates.Add(new VideoTrackGeometry(track.Id, track.Width, track.Height, track.FrameRate, track.HdrType, track.DolbyVisionProfile));
        }
        return updates;
    }

    private static bool LacksDolbyVisionProfile(TrackStreamInfoDto track) =>
        DynamicRange.IsDolbyVision(track.HdrType) && track.DolbyVisionProfile is null;
}

public static class DynamicRange
{
    public static bool HasNoKnownBaseLayer(string? hdrType) =>
        string.Equals(hdrType?.Trim(), "DoVi", StringComparison.OrdinalIgnoreCase);

    public static bool IsDolbyVision(string? hdrType) =>
        hdrType?.Contains("DoVi", StringComparison.OrdinalIgnoreCase) == true
        || hdrType?.Contains("Dolby", StringComparison.OrdinalIgnoreCase) == true;
}

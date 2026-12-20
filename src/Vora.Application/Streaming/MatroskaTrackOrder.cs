using Vora.Application.Streaming.Dtos;
using Vora.Infrastructure.Transcoding.Keyframes;

namespace Vora.Application.Streaming;

public static class MatroskaTrackOrder
{
    public const string RemuxReason = "Remux: The file keeps its track list after its first cluster, where the Android player, which reads from the start, can't find it. Copying streams to HLS.";

    private static readonly HashSet<string> MatroskaContainers = new(["mkv", "mk3d", "webm", "matroska"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ReadFromTheFront = new(["Android", "Android TV", "AndroidTV", "Fire TV"], StringComparer.OrdinalIgnoreCase);

    public static bool IsMatroska(string? container) => container is not null && MatroskaContainers.Contains(container.Trim());

    public static bool HiddenFrom(string? deviceType, MediaPartStreamInfoDto part) =>
        part.TracksAfterClusters && deviceType is not null && ReadFromTheFront.Contains(deviceType.Trim());

    public static void Mark(MediaStreamInfoDto media)
    {
        foreach (var part in media.Parts.Where(part => IsMatroska(part.Container)))
        {
            part.TracksAfterClusters = MatroskaLayout.TracksAfterFirstCluster(part.FilePath);
        }
    }
}

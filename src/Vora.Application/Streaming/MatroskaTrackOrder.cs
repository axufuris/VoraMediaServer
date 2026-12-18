using System.Collections.Concurrent;
using Vora.Application.Streaming.Dtos;
using Vora.Infrastructure.Transcoding.Keyframes;

namespace Vora.Application.Streaming;

public static class MatroskaTrackOrder
{
    public const string RemuxReason = "Remux: The file keeps its track list after its first cluster, where the Android player, which reads from the start, can't find it. Copying streams to HLS.";

    private const int Capacity = 4096;
    private static readonly HashSet<string> MatroskaContainers = new(["mkv", "mk3d", "webm", "matroska"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ReadFromTheFront = new(["Android", "Android TV", "AndroidTV", "Fire TV"], StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<(string Path, long Length, DateTime WrittenAt), bool> Known = new();

    public static bool IsMatroska(string? container) => container is not null && MatroskaContainers.Contains(container.Trim());

    public static bool HiddenFrom(string? deviceType, MediaPartStreamInfoDto part) =>
        part.TracksAfterClusters && deviceType is not null && ReadFromTheFront.Contains(deviceType.Trim());

    public static void Mark(MediaStreamInfoDto media)
    {
        foreach (var part in media.Parts.Where(part => IsMatroska(part.Container)))
        {
            part.TracksAfterClusters = TracksAfterClusters(part.FilePath);
        }
    }

    public static bool TracksAfterClusters(string path)
    {
        FileInfo file;
        try
        {
            file = new FileInfo(path);
            if (!file.Exists) return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }

        var key = (path, file.Length, file.LastWriteTimeUtc);
        if (Known.TryGetValue(key, out var known)) return known;

        bool late = MatroskaLayout.TracksAfterFirstCluster(path);
        if (Known.Count >= Capacity) Known.Clear();
        Known[key] = late;
        return late;
    }
}

using System.Globalization;

namespace Vora.Transcoding;

internal static class SegmentFiles
{
    public const string UnfinishedSegmentExtension = ".part";

    private static readonly Lock _segmentPublishLock = new();

    public static string SegmentPath(string targetDir, Guid mediaItemId, int segment) => Path.Combine(targetDir, $"{mediaItemId}_{segment}.ts");

    public static string SegmentListPath(string targetDir, Guid mediaItemId) => Path.Combine(targetDir, $"_ffmpeg_{mediaItemId}.list");

    public static int ComputeLeadingEdge(Guid mediaItemId, string targetDir)
    {
        if (!Directory.Exists(targetDir)) return -1;
        int leadingEdge = -1;
        var prefix = $"{mediaItemId}_";
        try
        {
            foreach (var f in Directory.EnumerateFiles(targetDir, $"{prefix}*.ts"))
            {
                var name = Path.GetFileNameWithoutExtension(f);
                if (name.Length <= prefix.Length) continue;
                var idxStr = name[prefix.Length..];
                if (int.TryParse(idxStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
                {
                    if (idx > leadingEdge) leadingEdge = idx;
                }
            }
        }
        catch
        {
            return leadingEdge;
        }
        return leadingEdge;
    }

    public static int FirstMissingSegment(Guid mediaItemId, string targetDir, int fromSegment)
    {
        var segment = fromSegment;
        while (File.Exists(SegmentPath(targetDir, mediaItemId, segment))) segment++;
        return segment;
    }

    public static void PublishFinishedSegments(string targetDir, string segmentListPath)
    {
        lock (_segmentPublishLock)
        {
            string listed;
            try
            {
                using var stream = new FileStream(segmentListPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                listed = reader.ReadToEnd();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;
            }

            int lastCompleteLine = listed.LastIndexOf('\n');
            if (lastCompleteLine < 0) return;
            foreach (var line in listed[..lastCompleteLine].Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var unfinished = Path.Combine(targetDir, Path.GetFileName(line));
                if (!unfinished.EndsWith(UnfinishedSegmentExtension, StringComparison.Ordinal) || !File.Exists(unfinished)) continue;
                try
                {
                    File.Move(unfinished, Path.ChangeExtension(unfinished, ".ts"), overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }

    public static void SettleUnfinishedSegments(Guid mediaItemId, string targetDir)
    {
        var segmentList = SegmentListPath(targetDir, mediaItemId);
        lock (_segmentPublishLock)
        {
            PublishFinishedSegments(targetDir, segmentList);
            DeleteQuietly(segmentList);
            DeleteUnfinishedSegments(mediaItemId, targetDir);
        }
    }

    public static void DeleteUnfinishedSegments(Guid mediaItemId, string targetDir)
    {
        if (!Directory.Exists(targetDir)) return;
        foreach (var unfinished in Directory.EnumerateFiles(targetDir, $"{mediaItemId}_*{UnfinishedSegmentExtension}")) DeleteQuietly(unfinished);
    }

    public static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

namespace Vora.Infrastructure.Transcoding.Keyframes;

internal static class MatroskaLayout
{
    private const uint EbmlHeaderId = 0x1A45DFA3;
    private const uint SegmentId = 0x18538067;
    private const uint TracksId = 0x1654AE6B;
    private const uint ClusterId = 0x1F43B675;
    private const int HeadLength = 4;

    public static bool TracksAfterFirstCluster(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.RandomAccess);
            return TracksAfterFirstCluster(stream);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    public static bool TracksAfterFirstCluster(Stream stream)
    {
        Span<byte> head = stackalloc byte[HeadLength];
        stream.Position = 0;
        if (stream.Read(head) < HeadLength || !MatroskaKeyframes.Matches(head)) return false;

        stream.Position = 0;
        var header = EbmlReader.ReadHeader(stream);
        if (header is not { Id: EbmlHeaderId, HasKnownSize: true }) return false;
        stream.Position += header.Value.Size;

        var segment = EbmlReader.ReadHeader(stream);
        if (segment?.Id != SegmentId) return false;
        long end = segment.Value.HasKnownSize ? Math.Min(stream.Length, stream.Position + segment.Value.Size) : stream.Length;

        while (stream.Position < end)
        {
            var element = EbmlReader.ReadHeader(stream);
            if (element is null) return false;
            if (element.Value.Id == TracksId) return false;
            if (element.Value.Id == ClusterId) return true;
            if (!element.Value.HasKnownSize) return false;
            stream.Position += element.Value.Size;
        }
        return false;
    }
}

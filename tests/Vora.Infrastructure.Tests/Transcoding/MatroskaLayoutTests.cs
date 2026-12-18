using System.Buffers.Binary;
using Vora.Infrastructure.Transcoding.Keyframes;

namespace Vora.Infrastructure.Tests.Transcoding;

public class MatroskaLayoutTests
{
    private const uint SeekHeadId = 0x114D9B74;
    private const uint InfoId = 0x1549A966;
    private const uint TracksId = 0x1654AE6B;
    private const uint ClusterId = 0x1F43B675;
    private const uint CuesId = 0x1C53BB6B;
    private const uint VoidId = 0xEC;

    private static readonly byte[] Empty = [];

    private static byte[] Ebml(uint id, params byte[][] children) => Ebml(id, children.SelectMany(child => child).ToArray());

    private static byte[] Ebml(uint id, byte[] body)
    {
        var size = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(size, (ulong)body.Length);
        size[0] = 0x01;
        return [.. IdBytes(id), .. size, .. body];
    }

    private static byte[] IdBytes(uint id)
    {
        var bytes = new List<byte>();
        for (uint value = id; value > 0; value >>= 8) bytes.Insert(0, (byte)value);
        return [.. bytes];
    }

    private static byte[] Unsigned(uint id, ulong value)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(bytes, value);
        return Ebml(id, bytes);
    }

    private static byte[] SeekEntry(uint target, ulong position) => Ebml(0x4DBB, Ebml(0x53AB, IdBytes(target)), Unsigned(0x53AC, position));

    private static byte[] Tracks() => Ebml(TracksId, Ebml(0xAE, Unsigned(0xD7, 1), Unsigned(0x83, 1)));

    private static byte[] Cluster() => Ebml(ClusterId, Unsigned(0xE7, 0), new byte[64]);

    private static byte[] Matroska(params byte[][] segmentChildren) =>
        [.. Ebml(0x1A45DFA3, Unsigned(0x4286, 1)), .. Ebml(0x18538067, segmentChildren.SelectMany(child => child).ToArray())];

    private static bool Read(byte[] file)
    {
        using var stream = new MemoryStream(file);
        return MatroskaLayout.TracksAfterFirstCluster(stream);
    }

    [Fact]
    public void Tracks_written_before_the_clusters_are_where_players_look()
    {
        Read(Matroska(Ebml(InfoId, Unsigned(0x2AD7B1, 1_000_000)), Tracks(), Cluster(), Ebml(CuesId, Empty))).Should().BeFalse();
    }

    [Fact]
    public void Tracks_written_after_the_clusters_are_out_of_a_front_reading_players_reach()
    {
        var file = Matroska(
            Ebml(SeekHeadId, SeekEntry(InfoId, 0), SeekEntry(CuesId, 4096), SeekEntry(TracksId, 8192)),
            Ebml(InfoId, Unsigned(0x2AD7B1, 1_000_000)),
            Ebml(VoidId, new byte[32]),
            Cluster(),
            Ebml(CuesId, Empty),
            Tracks());

        Read(file).Should().BeTrue();
    }

    [Fact]
    public void A_cluster_of_unknown_size_still_counts_as_the_first_cluster()
    {
        byte[] openCluster = [.. IdBytes(ClusterId), 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, .. Unsigned(0xE7, 0)];

        Read(Matroska(Ebml(InfoId, Empty), openCluster)).Should().BeTrue();
    }

    [Fact]
    public void An_element_of_unknown_size_before_any_cluster_leaves_the_file_as_it_was()
    {
        byte[] openInfo = [.. IdBytes(InfoId), 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];

        Read(Matroska(openInfo, Cluster(), Tracks())).Should().BeFalse();
    }

    [Fact]
    public void A_file_that_is_not_matroska_is_left_as_it_was()
    {
        Read([0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', 0, 0, 0, 0]).Should().BeFalse();
        Read([]).Should().BeFalse();
    }

    [Fact]
    public void A_segment_cut_short_before_any_cluster_is_left_as_it_was()
    {
        var file = Matroska(Ebml(InfoId, Empty), Tracks());

        Read(file[..^4]).Should().BeFalse();
    }

    [Fact]
    public void A_file_is_read_from_its_path()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.mkv");
        try
        {
            File.WriteAllBytes(path, Matroska(Ebml(InfoId, Empty), Cluster(), Tracks()));

            MatroskaLayout.TracksAfterFirstCluster(path).Should().BeTrue();
            MatroskaLayout.TracksAfterFirstCluster(path + ".missing").Should().BeFalse();
        }
        finally
        {
            File.Delete(path);
        }
    }
}

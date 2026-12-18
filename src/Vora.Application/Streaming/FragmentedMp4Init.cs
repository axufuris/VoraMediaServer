using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Vora.Application.Streaming;

public static class FragmentedMp4Init
{
    private static readonly HashSet<string> Containers = ["moov", "trak", "mdia", "minf", "stbl"];
    private static readonly HashSet<string> HevcEntries = ["hvc1", "hev1", "dvh1", "dvhe"];
    private static readonly HashSet<string> DolbyVisionBoxes = ["dvcC", "dvvC", "dvwC"];
    private const int SampleEntryHeader = 8 + 78;

    private readonly record struct Box(int Position, int Size, string Type)
    {
        public int End => Position + Size;
    }

    public static byte[]? WithDolbyVision(byte[] init, DolbyVisionConfiguration configuration)
    {
        if (FindHevcEntry(init) is not { } path) return null;
        var entry = path[^1];
        if (ChildBoxes(init, entry.Position + SampleEntryHeader, entry.End).Any(child => DolbyVisionBoxes.Contains(child.Type))) return null;

        var box = configuration.Box();
        var patched = new byte[init.Length + box.Length];
        init.AsSpan(0, entry.End).CopyTo(patched);
        box.CopyTo(patched, entry.End);
        init.AsSpan(entry.End).CopyTo(patched.AsSpan(entry.End + box.Length));
        foreach (var parent in path)
        {
            BinaryPrimitives.WriteUInt32BigEndian(patched.AsSpan(parent.Position), (uint)(parent.Size + box.Length));
        }
        Encoding.ASCII.GetBytes(configuration.SampleEntry).CopyTo(patched, entry.Position + 4);
        return patched;
    }

    public static string? HevcCodecString(byte[] init)
    {
        if (FindHevcEntry(init) is not { } path) return null;
        var entry = path[^1];
        if (ChildBoxes(init, entry.Position + SampleEntryHeader, entry.End).FirstOrDefault(child => child.Type == "hvcC") is not { Size: >= 8 + 13 } hvcC) return null;

        var record = init.AsSpan(hvcC.Position + 8, 13);
        int profileSpace = record[1] >> 6;
        bool highTier = (record[1] & 0x20) != 0;
        int profile = record[1] & 0x1F;
        uint compatibility = BinaryPrimitives.ReadUInt32BigEndian(record[2..6]);
        uint reversed = 0;
        for (int bit = 0; bit < 32; bit++)
        {
            if ((compatibility & (1u << bit)) != 0) reversed |= 1u << (31 - bit);
        }
        var constraints = record[6..12].ToArray();
        int last = Array.FindLastIndex(constraints, b => b != 0);
        int level = record[12];

        var codec = new StringBuilder("hvc1.");
        if (profileSpace > 0) codec.Append((char)('A' + profileSpace - 1));
        codec.Append(profile.ToString(CultureInfo.InvariantCulture))
            .Append('.').Append(reversed.ToString("X", CultureInfo.InvariantCulture))
            .Append('.').Append(highTier ? 'H' : 'L').Append(level.ToString(CultureInfo.InvariantCulture));
        for (int i = 0; i <= last; i++) codec.Append('.').Append(constraints[i].ToString("X2", CultureInfo.InvariantCulture));
        return codec.ToString();
    }

    public static HevcTrack? HevcTrackOf(byte[] init)
    {
        if (FindHevcEntry(init) is not { } path) return null;
        var entry = path[^1];
        if (path.FirstOrDefault(box => box.Type == "trak") is not { Size: > 8 } trak) return null;
        if (ChildBoxes(init, trak.Position + 8, trak.End).FirstOrDefault(child => child.Type == "tkhd") is not { Size: >= 32 } tkhd) return null;
        int trackIdAt = tkhd.Position + 12 + (init[tkhd.Position + 8] == 1 ? 16 : 8);
        if (trackIdAt + 4 > tkhd.End) return null;
        if (ChildBoxes(init, entry.Position + SampleEntryHeader, entry.End).FirstOrDefault(child => child.Type == "hvcC") is not { Size: >= 8 + 23 } hvcC) return null;
        return new HevcTrack(BinaryPrimitives.ReadUInt32BigEndian(init.AsSpan(trackIdAt)), (init[hvcC.Position + 8 + 21] & 3) + 1);
    }

    private static List<Box>? FindHevcEntry(byte[] init) => Find(init, 0, init.Length, []);

    private static List<Box>? Find(byte[] data, int start, int end, List<Box> path)
    {
        foreach (var box in ChildBoxes(data, start, end))
        {
            if (HevcEntries.Contains(box.Type)) return [.. path, box];
            int childStart = box.Type == "stsd" ? box.Position + 16 : Containers.Contains(box.Type) ? box.Position + 8 : -1;
            if (childStart < 0) continue;
            if (Find(data, childStart, box.End, [.. path, box]) is { } hit) return hit;
        }
        return null;
    }

    private static IEnumerable<Box> ChildBoxes(byte[] data, int start, int end)
    {
        int position = start;
        while (position + 8 <= end)
        {
            int size = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(position));
            if (size < 8 || position + size > end) yield break;
            yield return new Box(position, size, Encoding.ASCII.GetString(data, position + 4, 4));
            position += size;
        }
    }
}

public readonly record struct HevcTrack(uint TrackId, int NalLengthSize);

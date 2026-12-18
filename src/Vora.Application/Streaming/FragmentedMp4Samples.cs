using System.Buffers.Binary;
using System.Text;

namespace Vora.Application.Streaming;

public static class FragmentedMp4Samples
{
    private const uint BaseDataOffsetPresent = 0x1;
    private const uint SampleDescriptionIndexPresent = 0x2;
    private const uint DefaultDurationPresent = 0x8;
    private const uint DefaultSizePresent = 0x10;
    private const uint DefaultBaseIsMoof = 0x20000;
    private const uint DataOffsetPresent = 0x1;
    private const uint FirstSampleFlagsPresent = 0x4;
    private const uint SampleDurationPresent = 0x100;
    private const uint SampleSizePresent = 0x200;
    private const uint SampleFlagsPresent = 0x400;
    private const uint CompositionOffsetPresent = 0x800;

    private readonly record struct Box(long Position, long Size, int HeaderLength, string Type)
    {
        public long End => Position + Size;
        public long PayloadStart => Position + HeaderLength;
    }

    private sealed record Run(bool IsTrack, int DataOffsetField, int[] SizeFields, int[] Sizes, long Start)
    {
        public long End => Start + Sizes.Sum(size => (long)size);
    }

    private sealed record Fragment(Box Moof, Box Mdat, List<Run> Runs);

    public static IReadOnlyList<ReadOnlyMemory<byte>>? TrackSamples(byte[] segment, uint trackId)
    {
        if (Fragments(segment, trackId) is not { } fragments) return null;
        var samples = new List<ReadOnlyMemory<byte>>();
        foreach (var run in fragments.SelectMany(fragment => fragment.Runs).Where(run => run.IsTrack))
        {
            long position = run.Start;
            foreach (var size in run.Sizes)
            {
                samples.Add(segment.AsMemory((int)position, size));
                position += size;
            }
        }
        return samples;
    }

    public static byte[]? WithTrackSamples(byte[] segment, uint trackId, IReadOnlyList<byte[]> replacements)
    {
        if (Fragments(segment, trackId) is not { } fragments) return null;
        if (fragments.Sum(fragment => fragment.Runs.Where(run => run.IsTrack).Sum(run => run.Sizes.Length)) != replacements.Count) return null;

        using var output = new MemoryStream(segment.Length);
        long copied = 0;
        int next = 0;
        foreach (var fragment in fragments)
        {
            output.Write(segment, (int)copied, (int)(fragment.Moof.Position - copied));
            var moof = segment.AsSpan((int)fragment.Moof.Position, (int)fragment.Moof.Size).ToArray();
            var payload = new MemoryStream();
            long cursor = fragment.Mdat.PayloadStart;
            foreach (var run in fragment.Runs.OrderBy(run => run.Start))
            {
                payload.Write(segment, (int)cursor, (int)(run.Start - cursor));
                long offsetInMoof = fragment.Moof.Size + 8 + payload.Length;
                if (offsetInMoof > int.MaxValue) return null;
                BinaryPrimitives.WriteInt32BigEndian(moof.AsSpan(run.DataOffsetField - (int)fragment.Moof.Position), (int)offsetInMoof);
                long position = run.Start;
                for (int sample = 0; sample < run.Sizes.Length; sample++)
                {
                    if (run.IsTrack)
                    {
                        var replacement = replacements[next++];
                        payload.Write(replacement);
                        BinaryPrimitives.WriteUInt32BigEndian(moof.AsSpan(run.SizeFields[sample] - (int)fragment.Moof.Position), (uint)replacement.Length);
                    }
                    else
                    {
                        payload.Write(segment, (int)position, run.Sizes[sample]);
                    }
                    position += run.Sizes[sample];
                }
                cursor = run.End;
            }
            payload.Write(segment, (int)cursor, (int)(fragment.Mdat.End - cursor));

            output.Write(moof);
            if (payload.Length + 8 > uint.MaxValue) return null;
            Span<byte> header = stackalloc byte[8];
            BinaryPrimitives.WriteUInt32BigEndian(header, (uint)(payload.Length + 8));
            Encoding.ASCII.GetBytes("mdat", header[4..]);
            output.Write(header);
            payload.Position = 0;
            payload.CopyTo(output);
            copied = fragment.Mdat.End;
        }
        output.Write(segment, (int)copied, (int)(segment.Length - copied));
        return output.ToArray();
    }

    private static List<Fragment>? Fragments(byte[] segment, uint trackId)
    {
        var top = Children(segment, 0, segment.Length).ToList();
        if (top.Sum(box => box.Size) != segment.Length) return null;

        var fragments = new List<Fragment>();
        for (int i = 0; i < top.Count; i++)
        {
            if (top[i].Type != "moof") continue;
            if (i + 1 >= top.Count || top[i + 1].Type != "mdat") return null;
            if (Runs(segment, top[i], trackId) is not { } runs) return null;
            var mdat = top[i + 1];
            long cursor = mdat.PayloadStart;
            foreach (var run in runs.OrderBy(run => run.Start))
            {
                if (run.Start < cursor || run.End > mdat.End) return null;
                cursor = run.End;
            }
            fragments.Add(new Fragment(top[i], mdat, runs));
        }
        return fragments.Count > 0 ? fragments : null;
    }

    private static List<Run>? Runs(byte[] data, Box moof, uint trackId)
    {
        var runs = new List<Run>();
        foreach (var traf in Children(data, moof.PayloadStart, moof.End).Where(box => box.Type == "traf"))
        {
            var children = Children(data, traf.PayloadStart, traf.End).ToList();
            if (children.FirstOrDefault(box => box.Type == "tfhd") is not { Size: >= 16 } tfhd) return null;
            uint tfhdFlags = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan((int)tfhd.PayloadStart)) & 0xFFFFFF;
            if ((tfhdFlags & BaseDataOffsetPresent) != 0 || (tfhdFlags & DefaultBaseIsMoof) == 0) return null;
            int field = (int)tfhd.PayloadStart + 4;
            uint track = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(field));
            field += 4;
            if ((tfhdFlags & SampleDescriptionIndexPresent) != 0) field += 4;
            if ((tfhdFlags & DefaultDurationPresent) != 0) field += 4;
            int? defaultSize = (tfhdFlags & DefaultSizePresent) != 0 ? (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(field)) : null;

            foreach (var trun in children.Where(box => box.Type == "trun"))
            {
                if (ReadRun(data, trun, moof, track == trackId, defaultSize) is not { } run) return null;
                runs.Add(run);
            }
        }
        return runs;
    }

    private static Run? ReadRun(byte[] data, Box trun, Box moof, bool isTrack, int? defaultSize)
    {
        int position = (int)trun.PayloadStart;
        if (trun.End - position < 8) return null;
        uint flags = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(position)) & 0xFFFFFF;
        int count = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(position + 4));
        position += 8;
        if ((flags & DataOffsetPresent) == 0) return null;
        int dataOffsetField = position;
        int dataOffset = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(position));
        position += 4;
        if ((flags & FirstSampleFlagsPresent) != 0) position += 4;

        bool sizePresent = (flags & SampleSizePresent) != 0;
        if (!sizePresent && (isTrack || defaultSize is null)) return null;
        int fieldsPerSample = new[] { SampleDurationPresent, SampleSizePresent, SampleFlagsPresent, CompositionOffsetPresent }.Count(flag => (flags & flag) != 0);
        if (count < 0 || position + (long)count * fieldsPerSample * 4 > trun.End) return null;
        int sizeAt = (flags & SampleDurationPresent) != 0 ? 4 : 0;

        var sizeFields = new int[count];
        var sizes = new int[count];
        for (int sample = 0; sample < count; sample++)
        {
            int entry = position + sample * fieldsPerSample * 4;
            sizeFields[sample] = entry + sizeAt;
            sizes[sample] = sizePresent ? (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(entry + sizeAt)) : defaultSize ?? 0;
            if (sizes[sample] < 0) return null;
        }
        return new Run(isTrack, dataOffsetField, sizeFields, sizes, moof.Position + dataOffset);
    }

    private static IEnumerable<Box> Children(byte[] data, long start, long end)
    {
        long position = start;
        while (position + 8 <= end)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan((int)position));
            int header = 8;
            if (size == 1)
            {
                if (position + 16 > end) yield break;
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan((int)position + 8));
                header = 16;
            }
            else if (size == 0)
            {
                size = end - position;
            }
            if (size < header || position + size > end) yield break;
            yield return new Box(position, size, header, Encoding.ASCII.GetString(data, (int)position + 4, 4));
            position += size;
        }
    }
}

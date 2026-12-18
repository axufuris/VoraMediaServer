namespace Vora.Application.Streaming;

public static class DolbyVisionRpus
{
    public const int RpuNalType = 62;
    public const int EnhancementLayerNalType = 63;
    private static readonly byte[] RpuHeader = [RpuNalType << 1, 1];
    private static readonly byte[] StartCode = [0, 0, 0, 1];

    public static byte[]? RpuOf(ReadOnlySpan<byte> sample, int lengthSize)
    {
        if (Nals(sample, lengthSize) is not { } nals) return null;
        foreach (var (start, length) in nals)
        {
            if (length > RpuHeader.Length && NalType(sample[start]) == RpuNalType) return sample.Slice(start + RpuHeader.Length, length - RpuHeader.Length).ToArray();
        }
        return null;
    }

    public static byte[]? WithRpu(ReadOnlySpan<byte> sample, int lengthSize, byte[]? rpu)
    {
        if (Nals(sample, lengthSize) is not { } nals) return null;
        using var output = new MemoryStream(sample.Length);
        foreach (var (start, length) in nals)
        {
            int type = NalType(sample[start]);
            if (type == EnhancementLayerNalType) continue;
            if (type == RpuNalType)
            {
                if (rpu is null) continue;
                WriteLength(output, RpuHeader.Length + rpu.Length, lengthSize);
                output.Write(RpuHeader);
                output.Write(rpu);
                continue;
            }
            output.Write(sample.Slice(start - lengthSize, length + lengthSize));
        }
        return output.ToArray();
    }

    public static byte[] RpuFile(IEnumerable<byte[]> rpus)
    {
        using var output = new MemoryStream();
        foreach (var rpu in rpus)
        {
            output.Write(StartCode);
            output.Write(rpu);
        }
        return output.ToArray();
    }

    public static List<byte[]> ReadRpuFile(ReadOnlySpan<byte> file)
    {
        var starts = new List<int>();
        for (int i = 0; i + 2 < file.Length; i++)
        {
            if (file[i] == 0 && file[i + 1] == 0 && file[i + 2] == 1)
            {
                starts.Add(i + 3);
                i += 2;
            }
        }

        var rpus = new List<byte[]>(starts.Count);
        for (int n = 0; n < starts.Count; n++)
        {
            int end = n + 1 < starts.Count ? starts[n + 1] - 3 : file.Length;
            while (end > starts[n] && file[end - 1] == 0) end--;
            rpus.Add(file[starts[n]..end].ToArray());
        }
        return rpus;
    }

    private static int NalType(byte header) => (header >> 1) & 0x3F;

    private static List<(int Start, int Length)>? Nals(ReadOnlySpan<byte> sample, int lengthSize)
    {
        if (lengthSize is < 1 or > 4) return null;
        var nals = new List<(int, int)>();
        int position = 0;
        while (position < sample.Length)
        {
            if (position + lengthSize > sample.Length) return null;
            int length = 0;
            for (int i = 0; i < lengthSize; i++) length = length << 8 | sample[position + i];
            position += lengthSize;
            if (length <= 0 || position + length > sample.Length) return null;
            nals.Add((position, length));
            position += length;
        }
        return nals;
    }

    private static void WriteLength(Stream output, int length, int lengthSize)
    {
        for (int i = lengthSize - 1; i >= 0; i--) output.WriteByte((byte)(length >> (8 * i)));
    }
}

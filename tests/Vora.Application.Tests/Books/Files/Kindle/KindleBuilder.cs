using System.Buffers.Binary;
using System.Text;

namespace Vora.Application.Tests.Books.Files.Kindle;

internal sealed class KindleBuilder
{
    private const int HeaderLength = 264;

    public string Text { get; set; } = "";
    public string Title { get; set; } = "The Paper Lighthouse";
    public int Version { get; set; } = 6;
    public int Compression { get; set; } = 1;
    public int Encryption { get; set; }
    public int TrailingFlags { get; set; }
    public int BaseRecord { get; set; }
    public List<(uint Type, byte[] Content)> Extra { get; } = [];
    public List<byte[]>? TextRecords { get; set; }
    public List<byte[]> HuffmanRecords { get; set; } = [];
    public List<byte[]>? ContentsIndex { get; set; }
    public List<byte[]>? SkeletonIndex { get; set; }
    public List<byte[]>? FragmentIndex { get; set; }
    public List<byte[]>? GuideIndex { get; set; }
    public byte[]? FlowTable { get; set; }
    public int FlowCount { get; set; }
    public List<byte[]> Resources { get; } = [];

    public KindleBuilder With(uint type, string value)
    {
        Extra.Add((type, Encoding.UTF8.GetBytes(value)));
        return this;
    }

    public KindleBuilder With(uint type, uint value)
    {
        Extra.Add((type, Number(value)));
        return this;
    }

    public byte[] Build() => Database(Records());

    public List<byte[]> Records()
    {
        var text = TextRecords ?? Encoding.UTF8.GetBytes(Text).Chunk(4096).ToList();
        var records = new List<byte[]> { Array.Empty<byte>() };
        records.AddRange(text);
        var header = new byte[HeaderLength + 16];
        foreach (var offset in new[] { 0x70, 0xC0, 0xF4, 0xF8, 0xFC, 0x104 }) Put(header, offset, uint.MaxValue);

        int Append(List<byte[]>? more, int field)
        {
            if (more is null || more.Count == 0) return 0;
            Put(header, field, (uint)records.Count);
            records.AddRange(more);
            return more.Count;
        }

        Put(header, 0x74, (uint)Append(HuffmanRecords, 0x70));
        Append(ContentsIndex, 0xF4);
        if (Version >= 8)
        {
            Append(FragmentIndex, 0xF8);
            Append(SkeletonIndex, 0xFC);
            Append(GuideIndex, 0x104);
            Append(FlowTable is null ? null : [FlowTable], 0xC0);
            Put(header, 0xC4, (uint)Math.Max(1, FlowCount));
        }
        Put(header, 0x6C, (uint)records.Count);
        records.AddRange(Resources);

        PutShort(header, 0, Compression);
        PutShort(header, 8, text.Count);
        PutShort(header, 10, 4096);
        PutShort(header, 12, Encryption);
        "MOBI"u8.CopyTo(header.AsSpan(16));
        Put(header, 20, HeaderLength);
        Put(header, 28, 65001);
        Put(header, 36, (uint)Version);
        Put(header, 0x5C, 9);
        Put(header, 0x68, (uint)Version);
        PutShort(header, 0xF2, TrailingFlags);
        Put(header, 0x80, 0x40);

        List<byte> extra = [.. "EXTH"u8, .. Number(0), .. Number((uint)Extra.Count)];
        foreach (var (type, content) in Extra) extra.AddRange([.. Number(type), .. Number((uint)content.Length + 8), .. content]);
        var title = Encoding.UTF8.GetBytes(Title);
        Put(header, 0x54, (uint)(header.Length + extra.Count));
        Put(header, 0x58, (uint)title.Length);
        records[0] = [.. header, .. extra, .. title];
        return records;
    }

    public static byte[] Database(List<byte[]> records)
    {
        var head = new byte[78 + records.Count * 8 + 2];
        "BOOKMOBI"u8.CopyTo(head.AsSpan(60));
        PutShort(head, 76, records.Count);
        var offset = head.Length;
        for (var index = 0; index < records.Count; index++)
        {
            Put(head, 78 + index * 8, (uint)offset);
            offset += records[index].Length;
        }
        return [.. head, .. records.SelectMany(record => record)];
    }

    public static List<byte[]> Index((int Id, int Values)[] tags, IEnumerable<(string Name, Dictionary<int, int[]> Tags)> entries, params string[] labels)
    {
        var main = new byte[0xC0];
        "INDX"u8.CopyTo(main);
        Put(main, 4, 0xC0);
        Put(main, 24, 1);
        Put(main, 52, labels.Length == 0 ? 0u : 1u);
        List<byte> table = [.. "TAGX"u8, .. Number((uint)(12 + (tags.Length + 1) * 4)), .. Number(1)];
        for (var index = 0; index < tags.Length; index++) table.AddRange([(byte)tags[index].Id, (byte)tags[index].Values, (byte)(1 << index), 0]);
        table.AddRange([0, 0, 0, 1]);

        var data = new List<byte>(new byte[0xC0]);
        var positions = new List<int>();
        foreach (var (name, values) in entries)
        {
            positions.Add(data.Count);
            data.Add((byte)name.Length);
            data.AddRange(Encoding.ASCII.GetBytes(name));
            data.Add((byte)tags.Select((tag, index) => values.ContainsKey(tag.Id) ? 1 << index : 0).Sum());
            foreach (var tag in tags.Where(tag => values.ContainsKey(tag.Id))) data.AddRange(values[tag.Id].SelectMany(Variable));
        }
        var table2 = data.Count;
        data.AddRange("IDXT"u8);
        foreach (var position in positions) data.AddRange([(byte)(position >> 8), (byte)position]);
        var record = data.ToArray();
        "INDX"u8.CopyTo(record);
        Put(record, 20, (uint)table2);
        Put(record, 24, (uint)positions.Count);

        List<byte[]> records = [[.. main, .. table], record];
        if (labels.Length > 0) records.Add([.. labels.SelectMany(label => Variable(Encoding.UTF8.GetByteCount(label)).Concat(Encoding.UTF8.GetBytes(label))), 0]);
        return records;
    }

    public static int LabelOffset(string[] labels, int number) =>
        labels.Take(number).Sum(label => Encoding.UTF8.GetByteCount(label) + Variable(Encoding.UTF8.GetByteCount(label)).Length);

    public static byte[] Font(byte[] font, byte[] key)
    {
        using var packed = new MemoryStream();
        using (var zlib = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(font);
        var content = packed.ToArray();
        for (var index = 0; index < Math.Min(1040, content.Length); index++) content[index] ^= key[index % key.Length];
        return [.. "FONT"u8, .. Number((uint)font.Length), .. Number(3), .. Number((uint)(24 + key.Length)), .. Number((uint)key.Length), .. Number(24), .. key, .. content];
    }

    public static byte[] Number(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }

    private static byte[] Variable(int value)
    {
        var bytes = new List<byte> { (byte)(value & 0x7F | 0x80) };
        for (value >>= 7; value > 0; value >>= 7) bytes.Insert(0, (byte)(value & 0x7F));
        return [.. bytes];
    }

    private static void Put(byte[] target, int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(target.AsSpan(offset), value);

    private static void PutShort(byte[] target, int offset, int value) => BinaryPrimitives.WriteUInt16BigEndian(target.AsSpan(offset), (ushort)value);
}

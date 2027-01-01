using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Vora.Application.Books.Files.Kindle;

internal sealed record KindleIndexEntry(string Name, IReadOnlyDictionary<int, int[]> Tags)
{
    public int? Value(int tag, int position = 0) =>
        Tags.TryGetValue(tag, out var values) && values.Length > position ? values[position] : null;

    public int Required(int tag, int position = 0) =>
        Value(tag, position) ?? throw new BookFileException(BookFileProblem.Damaged, "The Kindle book's index is incomplete.");
}

internal sealed class KindleIndex
{
    private const int HeaderLength = 0xC0;
    private const int LongestRecord = 1024 * 1024;
    private const int MostEntries = 500_000;

    private readonly Dictionary<int, byte[]> _labels = [];
    private readonly List<KindleIndexEntry> _entries = [];

    public IReadOnlyList<KindleIndexEntry> Entries => _entries;

    public byte[]? Label(int? offset) => offset is { } key ? _labels.GetValueOrDefault(key) : null;

    public static KindleIndex Read(PalmDatabase database, int? start)
    {
        var index = new KindleIndex();
        if (start is not { } first) return index;

        var main = ReadHeader(database, first);
        var recordCount = UInt32(main, 24);
        for (var record = 0; record < UInt32(main, 52); record++)
        {
            index.ReadLabels(database.Read(first + recordCount + 1 + record), record * 0x10000);
        }

        var (controlBytes, tags) = ReadTagTable(main);
        for (var record = 1; record <= recordCount; record++)
        {
            index.ReadEntries(ReadHeader(database, first + record), controlBytes, tags);
        }
        return index;
    }

    private static byte[] ReadHeader(PalmDatabase database, int record)
    {
        var content = database.Read(record);
        return content.Length is >= HeaderLength and <= LongestRecord && content.AsSpan().StartsWith("INDX"u8) ? content : throw Damaged();
    }

    private static (int ControlBytes, List<Tag> Tags) ReadTagTable(byte[] record)
    {
        var start = UInt32(record, 4);
        if (start + 12 > record.Length || !record.AsSpan(start).StartsWith("TAGX"u8)) throw Damaged();
        var length = UInt32(record, start + 4);
        var tags = new List<Tag>();
        for (var position = start + 12; position + 4 <= start + length; position += 4)
        {
            tags.Add(new Tag(record[position], record[position + 1], record[position + 2], record[position + 3] == 1));
        }
        return (UInt32(record, start + 8), tags);
    }

    private void ReadEntries(byte[] record, int controlBytes, List<Tag> tags)
    {
        var positions = UInt32(record, 20);
        var count = UInt32(record, 24);
        if (count > MostEntries - _entries.Count) throw Damaged();
        var wideNames = ReadWideNames(record);
        for (var index = 0; index < count; index++)
        {
            var start = UInt16(record, positions + 4 + index * 2);
            var end = index + 1 < count ? UInt16(record, positions + 6 + index * 2) : positions;
            var nameLength = record[start];
            var name = record.AsSpan(start + 1, nameLength);
            var text = wideNames is null ? Encoding.Latin1.GetString(name) : string.Concat(name.ToArray().Select(value => wideNames[value]));
            _entries.Add(new KindleIndexEntry(text, ReadTags(record.AsSpan(0, end), start + 1 + nameLength, controlBytes, tags)));
        }
    }

    private static char[]? ReadWideNames(byte[] record)
    {
        var count = UInt32(record, 0xA8);
        var start = UInt32(record, 0xB0);
        if (UInt32(record, 0xA4) != 1 || count is 0 or > 256 || start + 4 + count * 2 > record.Length) return null;
        if (!record.AsSpan(start).StartsWith("ORDT"u8)) return null;

        var names = new char[256];
        for (var index = 0; index < count; index++)
        {
            names[index] = (char)UInt16(record, start + 4 + index * 2);
        }
        return names;
    }

    private static Dictionary<int, int[]> ReadTags(ReadOnlySpan<byte> entry, int start, int controlBytes, List<Tag> tags)
    {
        var position = start + controlBytes;
        var control = start;
        var pending = new List<(Tag Tag, int Count, bool IsByteLength)>();
        foreach (var tag in tags)
        {
            if (tag.EndsControlByte)
            {
                control++;
                continue;
            }

            var bits = entry[control] & tag.Mask;
            if (bits == 0) continue;
            if (bits == tag.Mask && BitOperations.PopCount((uint)tag.Mask) > 1)
            {
                pending.Add((tag, ReadNumber(entry, ref position), true));
            }
            else
            {
                pending.Add((tag, bits >> BitOperations.TrailingZeroCount(tag.Mask), false));
            }
        }

        var values = new Dictionary<int, int[]>();
        foreach (var (tag, count, isByteLength) in pending)
        {
            var read = new List<int>();
            if (isByteLength)
            {
                for (var end = position + count; position < end;) read.Add(ReadNumber(entry, ref position));
            }
            else
            {
                for (var index = 0; index < count * tag.ValuesPerEntry; index++) read.Add(ReadNumber(entry, ref position));
            }
            values[tag.Id] = [.. read];
        }
        return values;
    }

    private void ReadLabels(byte[] record, int baseOffset)
    {
        var position = 0;
        while (position < record.Length && record[position] != 0)
        {
            var offset = position;
            var length = ReadNumber(record, ref position);
            if (length > record.Length - position) return;
            _labels[baseOffset + offset] = record.AsSpan(position, length).ToArray();
            position += length;
        }
    }

    private static int ReadNumber(ReadOnlySpan<byte> content, ref int position)
    {
        var value = 0;
        while (position < content.Length)
        {
            var next = content[position++];
            value = (value << 7) | (next & 0x7F);
            if ((next & 0x80) != 0) return value & int.MaxValue;
        }
        throw Damaged();
    }

    private static int UInt16(byte[] record, int offset) => BinaryPrimitives.ReadUInt16BigEndian(record.AsSpan(offset));

    private static int UInt32(byte[] record, int offset)
    {
        var value = BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(offset));
        return value <= int.MaxValue / 2 ? (int)value : throw Damaged();
    }

    private static BookFileException Damaged() => new(BookFileProblem.Damaged, "The Kindle book's index is damaged.");

    private sealed record Tag(int Id, int ValuesPerEntry, int Mask, bool EndsControlByte);
}

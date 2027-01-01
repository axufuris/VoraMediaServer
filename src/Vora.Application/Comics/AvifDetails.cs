using System.Buffers.Binary;

namespace Vora.Application.Comics;

internal sealed record AvifDetails(int StoredWidth, int StoredHeight, int TurnsLeft, bool FlipsUpsideDown, bool FlipsSideways, bool IsWhole)
{
    public int Width => TurnsLeft % 2 == 0 ? StoredWidth : StoredHeight;
    public int Height => TurnsLeft % 2 == 0 ? StoredHeight : StoredWidth;

    public static AvifDetails? Read(ReadOnlySpan<byte> content)
    {
        if (!Find(content, "meta"u8, out var meta) || meta.Length < 4) return null;
        meta = meta[4..];
        if (!Find(meta, "pitm"u8, out var primary) || !Find(meta, "iprp"u8, out var properties)) return null;
        if (!Find(properties, "ipco"u8, out var values) || !Find(properties, "ipma"u8, out var owners)) return null;

        var primaryFields = new Fields(primary);
        var id = primaryFields.Version() == 0 ? primaryFields.Short() : primaryFields.Long();

        var (width, height, turns, upsideDown, sideways) = (0u, 0u, 0, false, false);
        var isWhole = Find(meta, "iinf"u8, out var items) && IsSinglePicture(items, id);
        foreach (var index in PropertiesOf(owners, id))
        {
            if (!At(values, index, out var type, out var value)) continue;
            if (type.SequenceEqual("ispe"u8) && value.Length >= 12)
            {
                width = BinaryPrimitives.ReadUInt32BigEndian(value[4..]);
                height = BinaryPrimitives.ReadUInt32BigEndian(value[8..]);
            }
            else if (type.SequenceEqual("irot"u8) && value.Length >= 1) turns = value[0] & 3;
            else if (type.SequenceEqual("imir"u8) && value.Length >= 1) (upsideDown, sideways) = ((value[0] & 1) == 0, (value[0] & 1) == 1);
            else if (type.SequenceEqual("clap"u8)) isWhole = false;
        }
        return width is 0 or > int.MaxValue || height is 0 or > int.MaxValue ? null : new AvifDetails((int)width, (int)height, turns, upsideDown, sideways, isWhole);
    }

    private static bool IsSinglePicture(ReadOnlySpan<byte> items, uint id)
    {
        var fields = new Fields(items);
        if (fields.Version() == 0) fields.Short();
        else fields.Long();
        var rest = fields.Rest;
        while (Next(ref rest, out var type, out var item))
        {
            if (!type.SequenceEqual("infe"u8)) continue;
            var itemFields = new Fields(item);
            var version = itemFields.Version();
            if (version < 2 || (version == 2 ? itemFields.Short() : itemFields.Long()) != id) continue;
            itemFields.Short();
            return itemFields.Rest.StartsWith("av01"u8);
        }
        return false;
    }

    private static List<int> PropertiesOf(ReadOnlySpan<byte> owners, uint id)
    {
        var fields = new Fields(owners);
        var version = fields.Version(out var flags);
        var count = fields.Long();
        for (var i = 0u; i < count && !fields.Failed; i++)
        {
            var owner = version == 0 ? fields.Short() : fields.Long();
            var indexes = new List<int>();
            for (var left = fields.Byte(); left > 0 && !fields.Failed; left--)
            {
                indexes.Add((int)((flags & 1) == 1 ? fields.Short() & 0x7FFF : fields.Byte() & 0x7F));
            }
            if (owner == id && !fields.Failed) return indexes;
        }
        return [];
    }

    private static bool At(ReadOnlySpan<byte> boxes, int index, out ReadOnlySpan<byte> type, out ReadOnlySpan<byte> body)
    {
        for (var at = 1; Next(ref boxes, out type, out body); at++)
        {
            if (at == index) return true;
        }
        return false;
    }

    private static bool Find(ReadOnlySpan<byte> boxes, ReadOnlySpan<byte> wanted, out ReadOnlySpan<byte> body)
    {
        while (Next(ref boxes, out var type, out body))
        {
            if (type.SequenceEqual(wanted)) return true;
        }
        return false;
    }

    private static bool Next(scoped ref ReadOnlySpan<byte> boxes, out ReadOnlySpan<byte> type, out ReadOnlySpan<byte> body)
    {
        type = body = default;
        if (boxes.Length < 8) return false;

        var header = 8;
        ulong length = BinaryPrimitives.ReadUInt32BigEndian(boxes);
        if (length == 0) length = (ulong)boxes.Length;
        else if (length == 1)
        {
            if (boxes.Length < 16) return false;
            header = 16;
            length = BinaryPrimitives.ReadUInt64BigEndian(boxes[8..]);
        }
        if (length < (ulong)header || length > (ulong)boxes.Length) return false;

        type = boxes[4..8];
        body = boxes[header..(int)length];
        boxes = boxes[(int)length..];
        return true;
    }

    private ref struct Fields(ReadOnlySpan<byte> content)
    {
        public ReadOnlySpan<byte> Rest { get; private set; } = content;
        public bool Failed { get; private set; }

        public uint Version() => Version(out _);

        public uint Version(out uint flags)
        {
            var both = Long();
            flags = both & 0xFFFFFF;
            return both >> 24;
        }

        public uint Byte() => Take(1) is { Length: 1 } bytes ? bytes[0] : 0u;
        public uint Short() => Take(2) is { Length: 2 } bytes ? BinaryPrimitives.ReadUInt16BigEndian(bytes) : 0u;
        public uint Long() => Take(4) is { Length: 4 } bytes ? BinaryPrimitives.ReadUInt32BigEndian(bytes) : 0u;

        private ReadOnlySpan<byte> Take(int length)
        {
            if (Rest.Length < length)
            {
                Failed = true;
                Rest = default;
                return default;
            }
            var taken = Rest[..length];
            Rest = Rest[length..];
            return taken;
        }
    }
}

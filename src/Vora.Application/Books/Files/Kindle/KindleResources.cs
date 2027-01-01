using System.Buffers.Binary;
using System.IO.Compression;

namespace Vora.Application.Books.Files.Kindle;

internal sealed record KindleResource(int Record, string Path, string MediaType);

internal sealed class KindleResources
{
    private const int ScrambledLength = 1040;
    private const int LongestFont = 32 * 1024 * 1024;
    private const int AllFonts = 128 * 1024 * 1024;
    private const int CompressedFont = 1;
    private const int ScrambledFont = 2;

    private readonly PalmDatabase _database;
    private readonly List<KindleResource?> _slots = [];
    private readonly Dictionary<int, byte[]> _fonts = [];
    private long _fontBytes;

    public KindleResources(PalmDatabase database, IEnumerable<(int Start, int End)> ranges)
    {
        _database = database;
        foreach (var (start, end) in ranges)
        {
            for (var record = start; record < end; record++) _slots.Add(Identify(record));
        }
    }

    public HashSet<KindleResource> Used { get; } = [];

    public KindleResource? Find(int number) => number >= 1 && number <= _slots.Count ? _slots[number - 1] : null;

    public KindleResource? Use(int number)
    {
        var resource = Find(number);
        if (resource is not null) Used.Add(resource);
        return resource;
    }

    public byte[] Read(KindleResource resource) => _fonts.GetValueOrDefault(resource.Record) ?? _database.Read(resource.Record);

    private KindleResource? Identify(int record)
    {
        if (_database.LengthOf(record) < 16) return null;
        var content = _database.Read(record);
        if (content.AsSpan().StartsWith("FONT"u8))
        {
            if (_fontBytes > AllFonts || ReadFont(content) is not { } font) return null;
            _fontBytes += font.Length;
            _fonts[record] = font;
            var isOpenType = font.AsSpan().StartsWith("OTTO"u8);
            return new KindleResource(record, $"fonts/font{_slots.Count + 1:0000}{(isOpenType ? ".otf" : ".ttf")}", isOpenType ? "font/otf" : "font/ttf");
        }
        return BookImage.KindOf(content) is { } picture
            ? new KindleResource(record, $"images/image{_slots.Count + 1:0000}{picture.Extension}", picture.MediaType)
            : null;
    }

    private static byte[]? ReadFont(byte[] record)
    {
        try
        {
            var flags = BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(8));
            var start = (int)BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(12));
            var keyLength = (int)BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(16));
            var keyStart = (int)BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(20));
            var font = record.AsSpan(start).ToArray();
            if ((flags & ScrambledFont) != 0 && keyLength > 0)
            {
                var key = record.AsSpan(keyStart, keyLength);
                for (var index = 0; index < Math.Min(ScrambledLength, font.Length); index++) font[index] ^= key[index % keyLength];
            }
            if ((flags & CompressedFont) == 0) return font;

            using var source = new BoundedReadStream(new ZLibStream(new MemoryStream(font), CompressionMode.Decompress), LongestFont, "A font");
            using var result = new MemoryStream();
            source.CopyTo(result);
            return result.ToArray();
        }
        catch (Exception ex) when (ex is BookFileException or ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            return null;
        }
    }
}

using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace Vora.Application.Books.Files.Kindle;

internal sealed class KindleHeader
{
    private const uint Missing = uint.MaxValue;
    private const int FirstKf8Version = 8;
    private const int ExthFlag = 0x40;

    private readonly byte[] _record;
    private readonly int _length;
    private readonly ILookup<uint, byte[]> _extra;

    public KindleHeader(PalmDatabase database, int start)
    {
        Start = start;
        _record = database.Read(start);
        if (_record.Length < 0x84 || !_record.AsSpan(16).StartsWith("MOBI"u8))
        {
            throw new BookFileException(BookFileProblem.NotABook, "The file isn't a Kindle book.");
        }

        Compression = UInt16(0);
        TextRecordCount = UInt16(8);
        IsEncrypted = UInt16(12) != 0;
        _length = (int)Math.Min(UInt32(20), (uint)_record.Length);
        Encoding = UInt32(28) == 65001 ? Encoding.UTF8 : BookXml.Windows1252;
        Version = (int)Math.Min(UInt32(36), int.MaxValue);
        _extra = ReadExtra().ToLookup(item => item.Type, item => item.Content);

        FirstResource = Index(0x6C) ?? start + TextRecordCount + 1;
        HuffmanStart = Index(0x70) ?? -1;
        HuffmanCount = (int)Math.Min(UInt32(0x74), ushort.MaxValue);
        ContentsIndex = HasField(0xF4) ? Index(0xF4) : null;
        TrailingFlags = _length >= 0xE4 && UInt32(0x68) >= 5 ? UInt16(0xF2) : 0;

        if (!IsKf8) return;
        FlowTable = HasField(0xC4) && UInt32(0xC4) > 1 ? Index(0xC0) : null;
        FragmentIndex = HasField(0xF8) ? Index(0xF8) : null;
        SkeletonIndex = HasField(0xFC) ? Index(0xFC) : null;
        GuideIndex = HasField(0x104) ? Index(0x104) : null;
    }

    public int Start { get; }
    public int Compression { get; }
    public int TextRecordCount { get; }
    public bool IsEncrypted { get; }
    public Encoding Encoding { get; }
    public int Version { get; }
    public int FirstResource { get; }
    public int HuffmanStart { get; }
    public int HuffmanCount { get; }
    public int TrailingFlags { get; }
    public int? ContentsIndex { get; }
    public int? FlowTable { get; }
    public int? FragmentIndex { get; }
    public int? SkeletonIndex { get; }
    public int? GuideIndex { get; }

    public bool IsKf8 => Version >= FirstKf8Version;

    public string? FullName
    {
        get
        {
            var offset = UInt32(0x54);
            var length = UInt32(0x58);
            return length == 0 || offset + (long)length > _record.Length ? null : Clean(_record.AsSpan((int)offset, (int)length));
        }
    }

    public uint Locale => UInt32(0x5C);

    public IEnumerable<string> Texts(uint type) => _extra[type].Select(content => Clean(content)).OfType<string>();

    public string? Text(uint type) => Texts(type).FirstOrDefault();

    public uint? Number(uint type) =>
        _extra[type].Where(content => content.Length == 4)
            .Select(content => (uint?)BinaryPrimitives.ReadUInt32BigEndian(content))
            .FirstOrDefault(value => value != Missing);

    private string? Clean(ReadOnlySpan<byte> content)
    {
        var text = WebUtility.HtmlDecode(Encoding.GetString(content)).Trim('\0', ' ', '\r', '\n', '\t');
        return text.Length == 0 ? null : text;
    }

    private bool HasField(int offset) => _length + 16 >= offset + 4;

    private int? Index(int offset)
    {
        var value = UInt32(offset);
        return value >= ushort.MaxValue ? null : (int)value + Start;
    }

    private int UInt16(int offset) => offset + 2 <= _record.Length ? BinaryPrimitives.ReadUInt16BigEndian(_record.AsSpan(offset)) : 0;

    private uint UInt32(int offset) => offset + 4 <= _record.Length ? BinaryPrimitives.ReadUInt32BigEndian(_record.AsSpan(offset)) : 0;

    private List<(uint Type, byte[] Content)> ReadExtra()
    {
        var items = new List<(uint, byte[])>();
        var position = _length + 16;
        if ((UInt32(0x80) & ExthFlag) == 0 || position + 12 > _record.Length || !_record.AsSpan(position).StartsWith("EXTH"u8)) return items;

        var count = UInt32(position + 8);
        position += 12;
        for (var index = 0; index < count && position + 8 <= _record.Length; index++)
        {
            var size = UInt32(position + 4);
            if (size < 8 || position + (long)size > _record.Length) break;
            items.Add((UInt32(position), _record.AsSpan(position + 8, (int)size - 8).ToArray()));
            position += (int)size;
        }
        return items;
    }
}

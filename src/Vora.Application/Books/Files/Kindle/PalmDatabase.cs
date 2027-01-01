using System.Buffers.Binary;

namespace Vora.Application.Books.Files.Kindle;

internal sealed class PalmDatabase
{
    private const int TypeOffset = 60;
    private const int CountOffset = 76;
    private const int ListOffset = 78;
    private const int ListEntryLength = 8;
    private const int LongestRecord = 64 * 1024 * 1024;

    private readonly Stream _stream;
    private readonly long[] _offsets;

    public PalmDatabase(Stream stream)
    {
        _stream = stream;
        var head = ReadAt(0, ListOffset);
        if (head.Length < ListOffset || !head.AsSpan(TypeOffset).StartsWith("BOOKMOBI"u8))
        {
            throw new BookFileException(BookFileProblem.NotABook, "The file isn't a Kindle book.");
        }

        Count = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(CountOffset));
        var list = ReadAt(ListOffset, Count * ListEntryLength);
        if (Count == 0 || list.Length < Count * ListEntryLength) throw CutShort();

        _offsets = new long[Count + 1];
        for (var index = 0; index < Count; index++)
        {
            _offsets[index] = BinaryPrimitives.ReadUInt32BigEndian(list.AsSpan(index * ListEntryLength));
            if (index > 0 && _offsets[index] < _offsets[index - 1]) throw CutShort();
        }
        _offsets[Count] = stream.Length;
    }

    public int Count { get; }

    public long LengthOf(int index) => index < 0 || index >= Count ? 0 : _offsets[index + 1] - _offsets[index];

    public byte[] Read(int index)
    {
        if (index < 0 || index >= Count) throw CutShort();
        var length = LengthOf(index);
        if (length < 0 || length > LongestRecord || _offsets[index + 1] > _stream.Length) throw CutShort();
        return ReadAt(_offsets[index], (int)length);
    }

    private byte[] ReadAt(long offset, int count)
    {
        if (offset >= _stream.Length) return [];
        var buffer = new byte[(int)Math.Min(count, _stream.Length - offset)];
        _stream.Position = offset;
        _stream.ReadExactly(buffer);
        return buffer;
    }

    private static BookFileException CutShort() =>
        new(BookFileProblem.Damaged, "The Kindle book is cut short or damaged.");
}

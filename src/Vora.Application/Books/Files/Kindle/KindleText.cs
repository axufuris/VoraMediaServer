using System.Buffers.Binary;

namespace Vora.Application.Books.Files.Kindle;

internal static class KindleText
{
    private const int Uncompressed = 1;
    private const int PalmDoc = 2;
    private const int Huffman = 0x4448;
    private const int LongestText = 128 * 1024 * 1024;

    public static byte[] Read(PalmDatabase database, KindleHeader header, CancellationToken cancellationToken)
    {
        var huffman = header.Compression == Huffman ? HuffmanText.Load(database, header) : null;
        using var text = new MemoryStream();
        for (var index = 1; index <= header.TextRecordCount; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var record = database.Read(header.Start + index);
            var content = record.AsSpan(0, record.Length - TrailingLength(record, header.TrailingFlags));
            switch (header.Compression)
            {
                case Uncompressed:
                    text.Write(content);
                    break;
                case PalmDoc:
                    text.Write(UnpackPalmDoc(content));
                    break;
                case Huffman when huffman is not null:
                    huffman.Unpack(content, text);
                    break;
                default:
                    throw new BookFileException(BookFileProblem.Unsupported, $"The Kindle book is compressed in a way Vora doesn't know ({header.Compression}).");
            }

            if (text.Length > LongestText)
            {
                throw new BookFileException(BookFileProblem.TooLarge, "The Kindle book's text is larger than any book's.");
            }
        }
        return text.ToArray();
    }

    internal static byte[] UnpackPalmDoc(ReadOnlySpan<byte> content)
    {
        var output = new List<byte>(content.Length * 2);
        var position = 0;
        while (position < content.Length)
        {
            var value = content[position++];
            if (value is >= 1 and <= 8)
            {
                var count = Math.Min(value, content.Length - position);
                output.AddRange(content.Slice(position, count));
                position += count;
            }
            else if (value < 0x80)
            {
                output.Add(value);
            }
            else if (value >= 0xC0)
            {
                output.Add((byte)' ');
                output.Add((byte)(value ^ 0x80));
            }
            else if (position < content.Length)
            {
                var pair = (value << 8) | content[position++];
                var distance = (pair >> 3) & 0x7FF;
                if (distance == 0 || distance > output.Count)
                {
                    throw new BookFileException(BookFileProblem.Damaged, "The Kindle book's text is damaged.");
                }
                for (var count = (pair & 7) + 3; count > 0; count--)
                {
                    output.Add(output[^distance]);
                }
            }
        }
        return [.. output];
    }

    internal static int TrailingLength(ReadOnlySpan<byte> record, int flags)
    {
        var end = record.Length;
        for (var remaining = flags >> 1; remaining > 0; remaining >>= 1)
        {
            if ((remaining & 1) != 0) end -= TrailingEntryLength(record[..Math.Max(0, end)]);
        }
        if ((flags & 1) != 0 && end > 0) end -= (record[end - 1] & 3) + 1;
        return record.Length - Math.Clamp(end, 0, record.Length);
    }

    private static int TrailingEntryLength(ReadOnlySpan<byte> record)
    {
        var length = 0;
        foreach (var value in record[^Math.Min(4, record.Length)..])
        {
            if ((value & 0x80) != 0) length = 0;
            length = (length << 7) | (value & 0x7F);
        }
        return length;
    }
}

internal sealed class HuffmanText
{
    private const int DeepestPhrase = 32;
    private const int LongestRecord = 4 * 1024 * 1024;
    private const int LongestPhrase = 64 * 1024;
    private const int AllUnpackedPhrases = 64 * 1024 * 1024;

    private readonly uint[] _shortCodes = new uint[256];
    private readonly ulong[] _lowest = new ulong[33];
    private readonly ulong[] _highest = new ulong[33];
    private readonly List<(byte[] Content, bool IsFinal)> _phrases = [];
    private long _unpackedPhrases;

    public static HuffmanText Load(PalmDatabase database, KindleHeader header)
    {
        if (header.HuffmanStart < 0 || header.HuffmanCount == 0) throw Damaged();
        var text = new HuffmanText();
        text.LoadCodes(database.Read(header.HuffmanStart));
        for (var index = 1; index < header.HuffmanCount; index++)
        {
            text.LoadPhrases(database.Read(header.HuffmanStart + index));
        }
        return text;
    }

    public void Unpack(ReadOnlySpan<byte> content, MemoryStream output) =>
        Unpack(content, output, output.Length + LongestRecord, 0);

    private void Unpack(ReadOnlySpan<byte> content, MemoryStream output, long longest, int depth)
    {
        if (depth > DeepestPhrase) throw Damaged();
        var bitsLeft = content.Length * 8;
        var bit = 0;
        while (bitsLeft > 0)
        {
            var code = Peek(content, bit);
            var entry = _shortCodes[code >> 24];
            var length = (int)(entry & 0x1F);
            if (length == 0) throw Damaged();

            ulong highest;
            if ((entry & 0x80) != 0)
            {
                highest = ((ulong)(entry >> 8) + 1 << (32 - length)) - 1;
            }
            else
            {
                while (length < 32 && code < _lowest[length]) length++;
                highest = _highest[length];
            }

            bitsLeft -= length;
            if (bitsLeft < 0) break;
            bit += length;

            var index = (highest - code) >> (32 - length);
            if (highest < code || index >= (ulong)_phrases.Count) throw Damaged();
            output.Write(Phrase((int)index, depth));
            if (output.Length > longest) throw Damaged();
        }
    }

    private byte[] Phrase(int index, int depth)
    {
        var (content, isFinal) = _phrases[index];
        if (isFinal) return content;

        using var unpacked = new MemoryStream();
        Unpack(content, unpacked, LongestPhrase, depth + 1);
        _unpackedPhrases += unpacked.Length;
        if (_unpackedPhrases > AllUnpackedPhrases) throw Damaged();
        var phrase = unpacked.ToArray();
        _phrases[index] = (phrase, true);
        return phrase;
    }

    private static uint Peek(ReadOnlySpan<byte> content, int bit)
    {
        Span<byte> window = stackalloc byte[8];
        window.Clear();
        var start = bit / 8;
        content.Slice(start, Math.Min(5, content.Length - start)).CopyTo(window);
        return (uint)(BinaryPrimitives.ReadUInt64BigEndian(window) << (bit % 8) >> 32);
    }

    private void LoadCodes(byte[] record)
    {
        if (!record.AsSpan().StartsWith("HUFF\0\0\0\x18"u8)) throw Damaged();
        var shortCodes = (int)BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(8));
        var ranges = (int)BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(12));
        for (var index = 0; index < _shortCodes.Length; index++)
        {
            _shortCodes[index] = BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(shortCodes + index * 4));
        }
        for (var length = 1; length <= 32; length++)
        {
            var range = record.AsSpan(ranges + (length - 1) * 8);
            _lowest[length] = (ulong)BinaryPrimitives.ReadUInt32BigEndian(range) << (32 - length);
            _highest[length] = ((ulong)BinaryPrimitives.ReadUInt32BigEndian(range[4..]) + 1 << (32 - length)) - 1;
        }
    }

    private void LoadPhrases(byte[] record)
    {
        if (!record.AsSpan().StartsWith("CDIC\0\0\0\x10"u8)) throw Damaged();
        var total = BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(8));
        var bits = (int)BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(12));
        if (bits > 16) throw Damaged();

        var count = Math.Min(1L << bits, total - (long)_phrases.Count);
        for (var index = 0; index < count; index++)
        {
            var offset = 16 + BinaryPrimitives.ReadUInt16BigEndian(record.AsSpan(16 + index * 2));
            var length = BinaryPrimitives.ReadUInt16BigEndian(record.AsSpan(offset));
            _phrases.Add((record.AsSpan(offset + 2, length & 0x7FFF).ToArray(), (length & 0x8000) != 0));
        }
    }

    private static BookFileException Damaged() => new(BookFileProblem.Damaged, "The Kindle book's text is damaged.");
}

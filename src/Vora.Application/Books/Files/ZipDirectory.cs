using System.Buffers.Binary;

namespace Vora.Application.Books.Files;

internal static class ZipDirectory
{
    private const int EndRecordLength = 22;
    private const int LongestComment = ushort.MaxValue;
    private const int Zip64LocatorLength = 20;
    private const int Zip64EndRecordLength = 56;
    private const int EntryHeaderLength = 46;
    private const int BufferLength = 64 * 1024;

    public static void RefuseTooManyEntries(Stream stream, int maxEntries)
    {
        using var directory = new BufferedStream(new UnclosedStream(stream), BufferLength);
        directory.Position = FindStart(stream);

        Span<byte> header = stackalloc byte[EntryHeaderLength];
        var entries = 0;
        while (directory.ReadAtLeast(header, EntryHeaderLength, throwOnEndOfStream: false) == EntryHeaderLength
               && header.StartsWith("PK\x01\x02"u8))
        {
            if (++entries > maxEntries)
            {
                throw new BookFileException(BookFileProblem.TooManyEntries, $"The archive holds more than {maxEntries} files.");
            }

            directory.Seek(
                BinaryPrimitives.ReadUInt16LittleEndian(header[28..])
                + BinaryPrimitives.ReadUInt16LittleEndian(header[30..])
                + BinaryPrimitives.ReadUInt16LittleEndian(header[32..]),
                SeekOrigin.Current);
        }
    }

    private static long FindStart(Stream stream)
    {
        var tailLength = (int)Math.Min(stream.Length, EndRecordLength + LongestComment);
        var tailStart = stream.Length - tailLength;
        var tail = new byte[tailLength];
        stream.Position = tailStart;
        stream.ReadExactly(tail);

        var end = tail.AsSpan().LastIndexOf("PK\x05\x06"u8);
        if (end < 0 || tailLength - end < EndRecordLength)
        {
            throw new BookFileException(BookFileProblem.Damaged, "The archive is cut short: its list of files is missing.");
        }

        long start = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end + 16));
        var hasMaskedFields = start == uint.MaxValue
            || BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(end + 4)) == ushort.MaxValue
            || BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(end + 10)) == ushort.MaxValue;
        if (hasMaskedFields) start = FindZip64Start(stream, tailStart + end) ?? start;
        if (start < 0 || start > stream.Length)
        {
            throw new BookFileException(BookFileProblem.Damaged, "The archive's list of files points outside the file.");
        }
        return start;
    }

    private static long? FindZip64Start(Stream stream, long endRecord)
    {
        var locator = new byte[Zip64LocatorLength];
        if (endRecord < Zip64LocatorLength) return null;
        stream.Position = endRecord - Zip64LocatorLength;
        stream.ReadExactly(locator);
        if (!locator.AsSpan().StartsWith("PK\x06\x07"u8)) return null;

        var recordOffset = BinaryPrimitives.ReadInt64LittleEndian(locator.AsSpan(8));
        if (recordOffset < 0 || recordOffset > stream.Length - Zip64EndRecordLength) return -1;
        var record = new byte[Zip64EndRecordLength];
        stream.Position = recordOffset;
        stream.ReadExactly(record);
        return record.AsSpan().StartsWith("PK\x06\x06"u8) ? BinaryPrimitives.ReadInt64LittleEndian(record.AsSpan(48)) : -1;
    }

    private sealed class UnclosedStream(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

using System.Buffers.Binary;
using System.Collections.Frozen;

namespace Vora.Application.Books.Files;

public static class BookFileSniffer
{
    private const int HeadLength = 1024;
    private const int TarMagicOffset = 257;
    private const int PalmTypeOffset = 60;
    private const int PalmRecordCountOffset = 76;
    private const int PalmRecordListOffset = 78;
    private const int MobiVersionOffset = 36;
    private const int MobiHeaderPeek = 40;
    private const int FirstKf8Version = 8;

    private static readonly FrozenSet<string> KindleExtensions =
        new[] { ".mobi", ".azw", ".azw3", ".kf8", ".prc" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> ComicExtensions =
        new[] { ".cbz", ".cbr", ".cb7", ".cbt" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static BookFileCheck Check(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Check(stream, Path.GetExtension(path));
    }

    public static BookFileCheck Check(Stream stream, string extension)
    {
        if (stream.Length == 0) return BookFileCheck.Refused(BookFileFormat.Unknown, "The file is empty.");

        var head = ReadAt(stream, 0, HeadLength);
        if (extension.Equals(".epub", StringComparison.OrdinalIgnoreCase))
        {
            return IsZip(head)
                ? BookFileCheck.Accepted(BookFileFormat.Epub)
                : Mismatch(stream, head, "EPUB");
        }
        if (extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return IsPdf(head)
                ? BookFileCheck.Accepted(BookFileFormat.Pdf)
                : Mismatch(stream, head, "PDF");
        }
        if (KindleExtensions.Contains(extension))
        {
            var kindle = KindleFormat(stream, head);
            return kindle == BookFileFormat.Unknown
                ? Mismatch(stream, head, "Kindle book")
                : BookFileCheck.Accepted(kindle);
        }
        if (ComicExtensions.Contains(extension))
        {
            var comic = ComicFormat(head);
            return comic == BookFileFormat.Unknown
                ? Mismatch(stream, head, "comic archive")
                : BookFileCheck.Accepted(comic);
        }

        return BookFileCheck.Refused(BookFileFormat.Unknown, $"Vora does not read {extension} files as books.");
    }

    private static BookFileCheck Mismatch(Stream stream, ReadOnlySpan<byte> head, string expected)
    {
        var found = ComicFormat(head);
        if (found == BookFileFormat.Unknown && IsPdf(head)) found = BookFileFormat.Pdf;
        if (found == BookFileFormat.Unknown) found = KindleFormat(stream, head);
        return BookFileCheck.Refused(found, $"The file is named as a {expected}, but its contents are not one.");
    }

    private static BookFileFormat ComicFormat(ReadOnlySpan<byte> head)
    {
        if (IsZip(head)) return BookFileFormat.ComicZip;
        if (head.StartsWith("Rar!\x1a\x07"u8)) return BookFileFormat.ComicRar;
        if (head.StartsWith((ReadOnlySpan<byte>)[0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C])) return BookFileFormat.ComicSevenZip;
        if (head.Length >= TarMagicOffset + 5 && head[TarMagicOffset..].StartsWith("ustar"u8)) return BookFileFormat.ComicTar;
        return BookFileFormat.Unknown;
    }

    private static BookFileFormat KindleFormat(Stream stream, ReadOnlySpan<byte> head)
    {
        if (head.StartsWith("TPZ"u8)) return BookFileFormat.KindleTopaz;
        if (head.StartsWith("CONT"u8) || head.StartsWith((ReadOnlySpan<byte>)[0xEA, (byte)'D', (byte)'R', (byte)'M', (byte)'I', (byte)'O', (byte)'N']))
        {
            return BookFileFormat.KindleKfx;
        }
        if (head.Length < PalmRecordListOffset + 8 || !head[PalmTypeOffset..].StartsWith("BOOKMOBI"u8)) return BookFileFormat.Unknown;
        if (BinaryPrimitives.ReadUInt16BigEndian(head[PalmRecordCountOffset..]) == 0) return BookFileFormat.Unknown;

        var firstRecord = BinaryPrimitives.ReadUInt32BigEndian(head[PalmRecordListOffset..]);
        var header = ReadAt(stream, firstRecord, MobiHeaderPeek);
        if (header.Length < MobiHeaderPeek || !header.AsSpan(16).StartsWith("MOBI"u8)) return BookFileFormat.Unknown;
        return BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(MobiVersionOffset)) >= FirstKf8Version
            ? BookFileFormat.Azw3
            : BookFileFormat.Mobi;
    }

    private static bool IsZip(ReadOnlySpan<byte> head) => head.StartsWith("PK\x03\x04"u8);

    private static bool IsPdf(ReadOnlySpan<byte> head) => head.IndexOf("%PDF-"u8) >= 0;

    private static byte[] ReadAt(Stream stream, long offset, int count)
    {
        if (offset >= stream.Length) return [];
        stream.Position = offset;
        var buffer = new byte[(int)Math.Min(count, stream.Length - offset)];
        stream.ReadExactly(buffer);
        return buffer;
    }
}

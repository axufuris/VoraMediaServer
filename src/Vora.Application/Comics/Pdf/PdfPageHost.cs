using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;

namespace Vora.Application.Comics.Pdf;

public static class PdfPageHost
{
    public const string Switch = "--vora-pdf-pages";
    internal const string SizesCommand = "sizes";
    internal const string DrawCommand = "draw";
    internal const string FactsCommand = "facts";
    internal const int Done = 0;
    internal const int Damaged = 20;
    internal const int Protected = 21;
    internal const int TooLarge = 22;
    internal const int NoLibrary = 23;
    internal const long MaxDrawnPixels = 40_000_000;
    private const int JpegQuality = 88;

    private const int MostContents = 5_000;
    private const int DeepestContents = 8;
    private const int LongestText = 500;
    private const int LargestTextBytes = 64 * 1024;

    public static bool IsRequested(string[] args) => args.Length > 0 && args[0] == Switch;

    public static int Run(string[] args)
    {
        using var output = Console.OpenStandardOutput();
        return Run(args, output);
    }

    internal static int Run(string[] args, Stream output)
    {
        if (args.Length < 3) return Damaged;
        if (Pdfium.LibraryPath() == null) return NoLibrary;

        Pdfium.FPDF_InitLibrary();
        var document = Pdfium.FPDF_LoadDocument(args[2], IntPtr.Zero);
        if (document == IntPtr.Zero)
        {
            return (uint)Pdfium.FPDF_GetLastError().Value is Pdfium.PasswordError or Pdfium.SecurityError ? Protected : Damaged;
        }

        return args[1] switch
        {
            SizesCommand => WriteSizes(document, int.Parse(args[3], CultureInfo.InvariantCulture), output),
            DrawCommand => Draw(document, int.Parse(args[3], CultureInfo.InvariantCulture), int.Parse(args[4], CultureInfo.InvariantCulture), output),
            FactsCommand => WriteFacts(document, output),
            _ => Damaged
        };
    }

    private static int WriteSizes(IntPtr document, int maxPages, Stream output)
    {
        var count = Pdfium.FPDF_GetPageCount(document);
        if (count > maxPages) return TooLarge;

        using var writer = new StreamWriter(output, new UTF8Encoding(false));
        for (var i = 0; i < count; i++)
        {
            var known = Pdfium.FPDF_GetPageSizeByIndexF(document, i, out var size) != 0;
            writer.Write(FormattableString.Invariant($"{(known ? size.Width : 0)} {(known ? size.Height : 0)}\n"));
        }
        return Done;
    }

    private static int WriteFacts(IntPtr document, Stream output)
    {
        var contents = new List<PdfContentsEntry>();
        AddContents(document, IntPtr.Zero, 0, contents, []);
        var facts = new PdfFacts(
            Text((text, length) => Pdfium.FPDF_GetMetaText(document, "Title", text, length)),
            Text((text, length) => Pdfium.FPDF_GetMetaText(document, "Author", text, length)),
            Pdfium.FPDF_GetPageCount(document),
            contents);
        JsonSerializer.Serialize(output, facts);
        return Done;
    }

    private static void AddContents(IntPtr document, IntPtr parent, int depth, List<PdfContentsEntry> contents, HashSet<IntPtr> seen)
    {
        for (var entry = Pdfium.FPDFBookmark_GetFirstChild(document, parent); entry != IntPtr.Zero && contents.Count < MostContents && seen.Add(entry); entry = Pdfium.FPDFBookmark_GetNextSibling(document, entry))
        {
            var bookmark = entry;
            if (Text((text, length) => Pdfium.FPDFBookmark_GetTitle(bookmark, text, length)) is { } title && PageOf(document, entry) is { } page) contents.Add(new PdfContentsEntry(title, page, depth));
            if (depth < DeepestContents) AddContents(document, entry, depth + 1, contents, seen);
        }
    }

    private static int? PageOf(IntPtr document, IntPtr bookmark)
    {
        var destination = Pdfium.FPDFBookmark_GetDest(document, bookmark);
        if (destination == IntPtr.Zero && Pdfium.FPDFBookmark_GetAction(bookmark) is var action && action != IntPtr.Zero) destination = Pdfium.FPDFAction_GetDest(document, action);
        if (destination == IntPtr.Zero) return null;
        var page = Pdfium.FPDFDest_GetDestPageIndex(document, destination);
        return page >= 0 && page < Pdfium.FPDF_GetPageCount(document) ? page : null;
    }

    private static string? Text(Func<byte[]?, CULong, CULong> read)
    {
        var length = (ulong)read(null, new CULong(0)).Value;
        if (length is <= 2 or > LargestTextBytes) return null;
        var bytes = new byte[length];
        read(bytes, new CULong((uint)length));
        var text = new string(Encoding.Unicode.GetString(bytes).Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        return text.Length == 0 ? null : text.Length <= LongestText ? text : text[..LongestText];
    }

    private static int Draw(IntPtr document, int index, int width, Stream output)
    {
        if (Pdfium.FPDF_GetPageSizeByIndexF(document, index, out var size) == 0 || size.Width <= 0 || size.Height <= 0) return Damaged;
        var page = Pdfium.FPDF_LoadPage(document, index);
        if (page == IntPtr.Zero) return Damaged;

        var (across, down) = Fit(size.Width, size.Height, width);
        var pixels = new byte[across * down * 4];
        var pinned = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            var bitmap = Pdfium.FPDFBitmap_CreateEx(across, down, Pdfium.BgraFormat, pinned.AddrOfPinnedObject(), across * 4);
            if (bitmap == IntPtr.Zero) return TooLarge;
            Pdfium.FPDFBitmap_FillRect(bitmap, 0, 0, across, down, new CULong(0xFFFFFFFF));
            Pdfium.FPDF_RenderPageBitmap(bitmap, page, 0, 0, across, down, 0, Pdfium.DrawAnnotations);
        }
        finally
        {
            pinned.Free();
        }

        using var image = Image.LoadPixelData<Bgra32>(pixels, across, down);
        image.SaveAsJpeg(output, new JpegEncoder { Quality = JpegQuality });
        return Done;
    }

    internal static (int Width, int Height) Fit(double pageWidth, double pageHeight, int width)
    {
        var height = width * pageHeight / pageWidth;
        var shrink = Math.Min(1, Math.Sqrt(MaxDrawnPixels / (width * height)));
        return (Math.Max(1, (int)(width * shrink)), (int)Math.Clamp(height * shrink, 1, 65_000));
    }
}

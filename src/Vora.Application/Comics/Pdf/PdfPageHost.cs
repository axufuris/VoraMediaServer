using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;

namespace Vora.Application.Comics.Pdf;

public static class PdfPageHost
{
    public const string Switch = "--vora-pdf-pages";
    internal const string SizesCommand = "sizes";
    internal const string DrawCommand = "draw";
    internal const int Done = 0;
    internal const int Damaged = 20;
    internal const int Protected = 21;
    internal const int TooLarge = 22;
    internal const int NoLibrary = 23;
    internal const long MaxDrawnPixels = 40_000_000;
    private const int JpegQuality = 88;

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

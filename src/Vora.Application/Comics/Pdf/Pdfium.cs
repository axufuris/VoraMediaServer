using System.Runtime.InteropServices;

namespace Vora.Application.Comics.Pdf;

internal static class Pdfium
{
    private const string Library = "pdfium";
    public const uint PasswordError = 4;
    public const uint SecurityError = 5;
    public const int BgraFormat = 4;
    public const int DrawAnnotations = 0x01;

    static Pdfium()
    {
        NativeLibrary.SetDllImportResolver(typeof(Pdfium).Assembly, (name, _, _) =>
            name == Library && LibraryPath() is { } path ? NativeLibrary.Load(path) : IntPtr.Zero);
    }

    public static string? LibraryPath()
    {
        var (system, file) = OperatingSystem.IsWindows() ? ("win", "pdfium.dll") : OperatingSystem.IsLinux() ? ("linux", "libpdfium.so") : (string.Empty, string.Empty);
        if (system.Length == 0) return null;
        var path = Path.Combine(AppContext.BaseDirectory, "pdfium", $"{system}-{RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}", file);
        return File.Exists(path) ? path : null;
    }

    [DllImport(Library)]
    public static extern void FPDF_InitLibrary();

    [DllImport(Library)]
    public static extern IntPtr FPDF_LoadDocument([MarshalAs(UnmanagedType.LPUTF8Str)] string path, IntPtr password);

    [DllImport(Library)]
    public static extern CULong FPDF_GetLastError();

    [DllImport(Library)]
    public static extern int FPDF_GetPageCount(IntPtr document);

    [DllImport(Library)]
    public static extern int FPDF_GetPageSizeByIndexF(IntPtr document, int index, out PageSize size);

    [DllImport(Library)]
    public static extern IntPtr FPDF_LoadPage(IntPtr document, int index);

    [DllImport(Library)]
    public static extern IntPtr FPDFBitmap_CreateEx(int width, int height, int format, IntPtr firstRow, int stride);

    [DllImport(Library)]
    public static extern int FPDFBitmap_FillRect(IntPtr bitmap, int left, int top, int width, int height, CULong color);

    [DllImport(Library)]
    public static extern void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int left, int top, int width, int height, int rotate, int flags);

    [StructLayout(LayoutKind.Sequential)]
    public struct PageSize
    {
        public float Width;
        public float Height;
    }
}

using SixLabors.ImageSharp;

namespace Vora.Application.Books.Files;

public sealed record BookImage(byte[] Content, string Extension, string MediaType, int Width, int Height)
{
    public static BookImage Read(byte[] content, BookArchiveLimits? limits = null)
    {
        var kind = KindOf(content) ?? throw new BookFileException(BookFileProblem.Unsupported, "The picture isn't in a format Vora reads.");
        var info = Identify(content);
        if ((long)info.Width * info.Height > (limits ?? BookArchiveLimits.Default).MaxImagePixels)
        {
            throw new BookFileException(BookFileProblem.TooLarge, $"The picture is {info.Width} x {info.Height}, more than Vora allows.");
        }
        return new BookImage(content, kind.Extension, kind.MediaType, info.Width, info.Height);
    }

    private static ImageInfo Identify(byte[] content)
    {
        try
        {
            return Image.Identify(content);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new BookFileException(BookFileProblem.Damaged, "The picture is damaged.", ex);
        }
    }

    internal static (string Extension, string MediaType)? KindOf(ReadOnlySpan<byte> content)
    {
        if (content.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return (".jpg", "image/jpeg");
        if (content.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G'])) return (".png", "image/png");
        if (content.StartsWith("GIF8"u8)) return (".gif", "image/gif");
        if (content.StartsWith("BM"u8)) return (".bmp", "image/bmp");
        if (content.Length > 12 && content.StartsWith("RIFF"u8) && content[8..].StartsWith("WEBP"u8)) return (".webp", "image/webp");
        return null;
    }
}

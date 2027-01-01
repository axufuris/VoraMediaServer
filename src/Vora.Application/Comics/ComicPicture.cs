using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Vora.Application.Books.Files;

namespace Vora.Application.Comics;

internal static class ComicPicture
{
    public const string Jpeg = "image/jpeg";
    public const int HeadLength = 256 * 1024;
    public static readonly IReadOnlyList<int> HeadLengths = [16 * 1024, HeadLength];
    public const string Avif = "image/avif";
    private const int JpegQuality = 85;
    private static readonly DecoderOptions FirstFrame = new() { MaxFrames = 1 };

    public static string? MediaTypeOf(ReadOnlySpan<byte> content)
    {
        if (BookImage.KindOf(content) is { } kind) return kind.MediaType;
        if (content.StartsWith("II*\0"u8) || content.StartsWith("MM\0*"u8)) return "image/tiff";
        if (content.Length > 12 && content[4..].StartsWith("ftypavi"u8)) return Avif;
        if (content.StartsWith((ReadOnlySpan<byte>)[0xFF, 0x0A]) || (content.Length > 12 && content[4..].StartsWith("JXL "u8))) return "image/jxl";
        return null;
    }

    public static bool BrowsersShow(string mediaType) => mediaType != "image/tiff";

    public static bool CanDecode(string mediaType) => mediaType is not (Avif or "image/jxl");

    public static (int Width, int Height)? SizeOf(ReadOnlyMemory<byte> content)
    {
        if (MediaTypeOf(content.Span) == Avif) return AvifDetails.Read(content.Span) is { } details ? (details.Width, details.Height) : null;
        if (content.Length > HeadLength && Identify(content.Span[..HeadLength]) is { } early) return early;
        return Identify(content.Span);
    }

    public static byte[] ResizeToJpeg(byte[] content, int width, AvifDetails? avif = null)
    {
        using var image = Image.Load<Rgba32>(FirstFrame, content);
        image.Mutate(picture =>
        {
            if (avif == null) picture.AutoOrient();
            else picture.RotateFlip(TurnOf(avif), FlipOf(avif));
            if (image.Width > width) picture.Resize(width, 0);
            picture.BackgroundColor(Color.White);
        });
        image.Metadata.ExifProfile = null;
        image.Metadata.XmpProfile = null;
        image.Metadata.IptcProfile = null;

        using var result = new MemoryStream();
        image.SaveAsJpeg(result, new JpegEncoder { Quality = JpegQuality });
        return result.ToArray();
    }

    public static byte[] CutToJpeg(byte[] content, int piece, int pieces)
    {
        using var image = Image.Load<Rgba32>(FirstFrame, content);
        var top = (int)((long)image.Height * piece / pieces);
        var bottom = Math.Max(top + 1, (int)((long)image.Height * (piece + 1) / pieces));
        image.Mutate(picture => picture.Crop(new Rectangle(0, top, image.Width, bottom - top)).BackgroundColor(Color.White));

        using var result = new MemoryStream();
        image.SaveAsJpeg(result, new JpegEncoder { Quality = JpegQuality });
        return result.ToArray();
    }

    private static RotateMode TurnOf(AvifDetails avif) => avif.TurnsLeft switch
    {
        1 => RotateMode.Rotate270,
        2 => RotateMode.Rotate180,
        3 => RotateMode.Rotate90,
        _ => RotateMode.None
    };

    private static FlipMode FlipOf(AvifDetails avif) => avif switch
    {
        { FlipsUpsideDown: true } => FlipMode.Vertical,
        { FlipsSideways: true } => FlipMode.Horizontal,
        _ => FlipMode.None
    };

    private static (int Width, int Height)? Identify(ReadOnlySpan<byte> content)
    {
        try
        {
            var info = Image.Identify(content);
            if (info.Width <= 0 || info.Height <= 0) return null;
            var turned = info.Metadata.ExifProfile is { } exif && exif.TryGetValue(ExifTag.Orientation, out var orientation) && orientation.Value is >= 5 and <= 8;
            return turned ? (info.Height, info.Width) : (info.Width, info.Height);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }
}

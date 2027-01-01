using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Vora.Application.Books.Files;

namespace Vora.Application.Books.Reading.Documents;

public static class TvPicture
{
    public const int LongestSide = 2048;
    private const int ShortestSide = 64;
    private const int JpegQuality = 88;
    private static readonly DecoderOptions FirstFrame = new() { MaxFrames = 1 };

    public static EbookContent Fit(byte[] content, int? side)
    {
        var picture = BookImage.Read(content);
        var limit = Math.Clamp(side ?? LongestSide, ShortestSide, LongestSide);
        if (picture.MediaType is "image/jpeg" or "image/png" && Math.Max(picture.Width, picture.Height) <= limit) return new EbookContent(content, picture.MediaType);

        try
        {
            using var image = Image.Load<Rgba32>(FirstFrame, content);
            image.Mutate(drawing =>
            {
                drawing.AutoOrient();
                if (Math.Max(image.Width, image.Height) > limit) drawing.Resize(new ResizeOptions { Mode = ResizeMode.Max, Size = new Size(limit, limit) });
            });
            image.Metadata.ExifProfile = null;
            image.Metadata.XmpProfile = null;
            image.Metadata.IptcProfile = null;

            using var output = new MemoryStream();
            if (IsSeeThrough(image))
            {
                image.SaveAsPng(output);
                return new EbookContent(output.ToArray(), "image/png");
            }
            image.SaveAsJpeg(output, new JpegEncoder { Quality = JpegQuality });
            return new EbookContent(output.ToArray(), "image/jpeg");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new BookFileException(BookFileProblem.Damaged, "The picture is damaged.", ex);
        }
    }

    private static bool IsSeeThrough(Image<Rgba32> image)
    {
        var found = false;
        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height && !found; y++)
            {
                foreach (ref readonly var pixel in rows.GetRowSpan(y))
                {
                    if (pixel.A == byte.MaxValue) continue;
                    found = true;
                    break;
                }
            }
        });
        return found;
    }
}

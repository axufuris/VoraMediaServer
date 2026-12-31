using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Vora.Application.Templates;

/// <summary>
/// Turns an uploaded picture into one every client can draw: turned the right way up, at most 2560 wide,
/// and without the camera data, which can hold the place a photo was taken.
/// </summary>
public static class TemplatePicture
{
    public const string NamePrefix = "picture-";

    /// <summary>An upload the saved template does not show: one just added in the editor, or one that was replaced.</summary>
    public static bool IsUnused(string fileName, string manifestJson) =>
        fileName.StartsWith(NamePrefix, StringComparison.Ordinal) && !manifestJson.Contains(fileName, StringComparison.Ordinal);

    private const long MaxPixels = 80_000_000;
    public const int LongestSide = 2560;
    private static readonly Size Largest = new(LongestSide, LongestSide);

    private static readonly Size SoftSize = new(480, 480);
    private const float SoftBlur = 8;

    public static (byte[] Content, string Extension) Prepare(byte[] upload) => Convert(upload, Largest);

    /// <summary>A small, blurred copy. A device that cannot blur draws it behind a template's glass menus and dialogs.</summary>
    public static (byte[] Content, string Extension) Soften(byte[] picture) => Convert(picture, SoftSize, SoftBlur);

    private static (byte[] Content, string Extension) Convert(byte[] upload, Size largest, float blur = 0)
    {
        try
        {
            var info = Image.Identify(upload);
            if ((long)info.Width * info.Height > MaxPixels) throw new TemplateEditException("That picture has too many pixels.");

            using var image = Image.Load<Rgba32>(upload);
            image.Mutate(picture =>
            {
                picture.AutoOrient();
                if (image.Width > largest.Width || image.Height > largest.Height)
                {
                    picture.Resize(new ResizeOptions { Size = largest, Mode = ResizeMode.Max });
                }
                if (blur > 0) picture.GaussianBlur(blur);
            });
            image.Metadata.ExifProfile = null;
            image.Metadata.XmpProfile = null;
            image.Metadata.IptcProfile = null;

            using var result = new MemoryStream();
            var seeThrough = IsSeeThrough(image);
            if (seeThrough) image.Save(result, new PngEncoder());
            else image.Save(result, new JpegEncoder { Quality = 86 });
            return (result.ToArray(), seeThrough ? ".png" : ".jpg");
        }
        catch (Exception ex) when (ex is ImageFormatException or NotSupportedException)
        {
            throw new TemplateEditException("That picture could not be read. Use a JPEG, PNG or WebP picture.");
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

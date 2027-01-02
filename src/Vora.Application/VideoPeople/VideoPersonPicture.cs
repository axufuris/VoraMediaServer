using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Vora.Application.VideoPeople.Requests;

namespace Vora.Application.VideoPeople;

public static class VideoPersonPicture
{
    public const int Side = 720;
    private const long MaxPixels = 80_000_000;

    public static byte[] Prepare(byte[] picture, PictureCrop? crop)
    {
        try
        {
            var info = Image.Identify(picture);
            if ((long)info.Width * info.Height > MaxPixels) throw new InvalidOperationException("That picture has too many pixels.");

            using var image = Image.Load<Rgb24>(picture);
            image.Mutate(x => x.AutoOrient().BackgroundColor(Color.White));
            var part = PartOf(image.Width, image.Height, crop);
            var side = Math.Min(Side, Math.Max(part.Width, part.Height));
            image.Mutate(x => x.Crop(part).Resize(new ResizeOptions { Size = new Size(side, side), Mode = ResizeMode.Crop }));
            image.Metadata.ExifProfile = null;
            image.Metadata.XmpProfile = null;
            image.Metadata.IptcProfile = null;

            using var result = new MemoryStream();
            image.Save(result, new JpegEncoder { Quality = 88 });
            return result.ToArray();
        }
        catch (Exception ex) when (ex is ImageFormatException or NotSupportedException)
        {
            throw new InvalidOperationException("That picture could not be read. Use a JPEG, PNG or WebP picture.");
        }
    }

    public static Rectangle PartOf(int width, int height, PictureCrop? crop)
    {
        if (crop is null || !IsUsable(crop))
        {
            var square = Math.Min(width, height);
            return new Rectangle((width - square) / 2, (height - square) / 2, square, square);
        }

        var left = Math.Clamp((int)Math.Round(crop.X * width), 0, width - 1);
        var top = Math.Clamp((int)Math.Round(crop.Y * height), 0, height - 1);
        return new Rectangle(
            left,
            top,
            Math.Clamp((int)Math.Round(crop.Width * width), 1, width - left),
            Math.Clamp((int)Math.Round(crop.Height * height), 1, height - top));
    }

    private static bool IsUsable(PictureCrop crop) =>
        double.IsFinite(crop.X) && double.IsFinite(crop.Y) && crop.Width is > 0 and <= 1 && crop.Height is > 0 and <= 1 && crop.X is >= 0 and < 1 && crop.Y is >= 0 and < 1;
}

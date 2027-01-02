using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Vora.Application.Artwork.Collages;

public static class CoverCollageArtist
{
    private const int Width = 800;
    private const int TallHeight = 1200;
    private const int SquareHeight = 800;
    private const int Gap = 8;
    private const int Edge = 3;
    private const int SoftScale = 8;

    public static byte[] Draw(bool isSquare, IReadOnlyList<byte[]> covers)
    {
        var size = new Size(Width, isSquare ? SquareHeight : TallHeight);
        using var image = covers.Count >= CoverCollageAddress.MostCovers ? DrawGrid(size, covers) : DrawStack(size, covers);
        using var bytes = new MemoryStream();
        image.Save(bytes, new JpegEncoder { Quality = 90 });
        return bytes.ToArray();
    }

    private static Image<Rgba32> DrawGrid(Size size, IReadOnlyList<byte[]> covers)
    {
        var image = new Image<Rgba32>(size.Width, size.Height, Color.Black.ToPixel<Rgba32>());
        var cell = new Size((size.Width - Gap) / 2, (size.Height - Gap) / 2);
        for (var index = 0; index < CoverCollageAddress.MostCovers; index++)
        {
            using var cover = Fitted(covers[index], cell);
            var place = new Point(index % 2 * (cell.Width + Gap), index / 2 * (cell.Height + Gap));
            image.Mutate(canvas => canvas.DrawImage(cover, place, 1f));
        }
        return image;
    }

    private static Image<Rgba32> DrawStack(Size size, IReadOnlyList<byte[]> covers)
    {
        var image = Backdrop(covers[0], size);
        var share = covers.Count == 2 ? 0.66f : 0.58f;
        var margin = size.Width / 20;
        var tile = new Size((int)(size.Width * share), (int)(size.Height * share));
        var room = new Size(size.Width - margin * 2 - tile.Width, size.Height - margin * 2 - tile.Height);
        for (var index = covers.Count - 1; index >= 0; index--)
        {
            var step = covers.Count == 1 ? 0f : index / (covers.Count - 1f);
            var place = new Point(margin + (int)(room.Width * step), margin + (int)(room.Height * (1f - step)));
            CastShadow(image, new Rectangle(place, tile));
            using var framed = new Image<Rgba32>(tile.Width, tile.Height, new Rgba32(235, 235, 235));
            using var cover = Fitted(covers[index], new Size(tile.Width - Edge * 2, tile.Height - Edge * 2));
            framed.Mutate(canvas => canvas.DrawImage(cover, new Point(Edge, Edge), 1f));
            image.Mutate(canvas => canvas.DrawImage(framed, place, 1f));
        }
        return image;
    }

    private static Image<Rgba32> Backdrop(byte[] cover, Size size)
    {
        var backdrop = Fitted(cover, size / SoftScale);
        backdrop.Mutate(canvas => canvas.GaussianBlur(6f).Brightness(0.4f).Resize(size, KnownResamplers.Bicubic, false));
        return backdrop;
    }

    private static void CastShadow(Image<Rgba32> image, Rectangle tile)
    {
        const int reach = 6;
        var small = tile.Size / SoftScale;
        using var shadow = new Image<Rgba32>(small.Width + reach * 2, small.Height + reach * 2);
        using var shape = new Image<Rgba32>(small.Width, small.Height, new Rgba32(0, 0, 0, 190));
        shadow.Mutate(canvas => canvas.DrawImage(shape, new Point(reach, reach), 1f).GaussianBlur(2f).Resize(new Size(shadow.Width, shadow.Height) * SoftScale, KnownResamplers.Bicubic, false));
        image.Mutate(canvas => canvas.DrawImage(shadow, new Point(tile.X - reach * SoftScale, tile.Y - reach * SoftScale + SoftScale), 1f));
    }

    private static Image<Rgba32> Fitted(byte[] cover, Size size)
    {
        var image = Image.Load<Rgba32>(cover);
        image.Mutate(canvas => canvas.Resize(new ResizeOptions { Size = size, Mode = ResizeMode.Crop, Sampler = KnownResamplers.Lanczos3 }));
        return image;
    }
}

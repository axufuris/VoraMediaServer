using System.Security.Cryptography;
using System.Text;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Vora.Application.Artwork.Drawn;

public static class DrawnCoverArtist
{
    private const int Width = 800;
    private const int TallHeight = 1200;
    private const int SquareHeight = 800;
    private const float Margin = 50f;
    private const float LargestTitle = 148f;
    private const float SmallestTitle = 54f;
    private const float TitleStep = 6f;
    private const float LargestCreator = 50f;
    private const float SmallestCreator = 38f;
    private const int LongestText = 200;

    public static byte[] Draw(DrawnCover cover)
    {
        var square = cover.Kind == DrawnCoverKind.Audiobook;
        var height = square ? SquareHeight : TallHeight;
        var palette = DrawnCoverPalette.For(cover);
        var chance = new Random(BitConverter.ToInt32(SHA256.HashData(Encoding.UTF8.GetBytes(cover.Title)), 0));

        using var image = new Image<Rgba32>(Width, height);
        image.Mutate(context => context.Paint(canvas =>
        {
            canvas.Fill(new LinearGradientBrush(new PointF(0, 0), new PointF(Width * 0.35f, height), GradientRepetitionMode.None,
                new ColorStop(0f, palette.Top), new ColorStop(1f, palette.Bottom)));
            var words = Words(cover, height, square);
            var artHeight = square ? 0.28f : words == null ? 0.35f : 0.34f;
            var artTop = words == null ? (1f - artHeight) / 2 : square ? 0.085f : 0.09f;
            var artWidth = square ? 0.72f : 0.80f;
            DrawnCoverMotifs.Draw(canvas, cover, palette, new RectangleF(Width * (1 - artWidth) / 2, height * artTop, Width * artWidth, height * artHeight), chance);
            canvas.Draw(Pens.Solid(Color.White.WithAlpha(0.35f), 3f), new PathBuilder().AddRoundedRectangle(new RectangleF(20, 20, Width - 40, height - 40), 26f).Build());
            if (words != null) Write(canvas, words, palette, height, square);
            DrawMark(canvas, height - (square ? 48f : 62f), square ? 26f : 34f);
        }));

        using var bytes = new MemoryStream();
        image.Save(bytes, new JpegEncoder { Quality = 90 });
        return bytes.ToArray();
    }

    private static Lettering? Words(DrawnCover cover, int height, bool square)
    {
        var fonts = DrawnCoverFonts.Shared;
        var title = Tidy(cover.Title);
        if (title.Length == 0 || !fonts.CanWrite(title)) return null;

        var detail = Line(cover.Detail, 92f, 60f);
        var creator = Line(cover.Creator, LargestCreator, SmallestCreator);
        var room = height * (square ? 0.49f : 0.44f) - Taken(detail) - Taken(creator);
        return new Lettering(Fit(title, room), detail, creator);
    }

    private static Piece Fit(string title, float room)
    {
        for (var size = LargestTitle; size >= SmallestTitle; size -= TitleStep)
        {
            var piece = Set(title, size);
            if (piece.Height <= room && LongestWord(title, size) <= Width - Margin * 2) return piece;
        }
        var smallest = Set(title, SmallestTitle);
        var lines = Math.Max(1, (int)(room / LineHeight(SmallestTitle)));
        smallest.Options.MaxLines = lines;
        smallest.Options.TextEllipsis = TextEllipsis.Standard;
        smallest.Options.WordBreaking = WordBreaking.BreakWord;
        return smallest with { Height = TextMeasurer.MeasureAdvance(title, smallest.Options).Height };
    }

    private static Piece? Line(string? text, float largest, float smallest)
    {
        var tidy = Tidy(text);
        if (tidy.Length == 0 || !DrawnCoverFonts.Shared.CanWrite(tidy)) return null;

        var size = Math.Clamp(largest * (Width - Margin * 2) / WidthOf(tidy, largest), smallest, largest);
        var piece = Set(tidy, size);
        piece.Options.MaxLines = 1;
        piece.Options.TextEllipsis = TextEllipsis.Standard;
        return piece with { Height = LineHeight(size) };
    }

    private static Piece Set(string text, float size)
    {
        var options = DrawnCoverFonts.Shared.Options(text, size);
        options.WrappingLength = Width - Margin * 2;
        options.HorizontalAlignment = HorizontalAlignment.Center;
        options.TextAlignment = TextAlignment.Center;
        options.LineSpacing = 0.96f;
        return new Piece(text, options, TextMeasurer.MeasureAdvance(text, options).Height);
    }

    private static float LongestWord(string title, float size) =>
        title.Split(' ').Where(word => !word.Any(BreaksAnywhere)).Select(word => WidthOf(word, size)).DefaultIfEmpty().Max();

    private static float WidthOf(string text, float size) =>
        TextMeasurer.MeasureAdvance(text, DrawnCoverFonts.Shared.Options(text, size)).Width;

    private static bool BreaksAnywhere(char letter) =>
        letter is >= '\u0E00' and <= '\u0EFF' or >= '\u2E80' and <= '\u9FFF' or >= '\uF900' and <= '\uFAFF';

    private static void Write(DrawingCanvas canvas, Lettering words, DrawnCoverPalette palette, int height, bool square)
    {
        var top = height * (square ? 0.40f : 0.465f);
        var bottom = height * (square ? 0.90f : 0.925f);
        var used = words.Title.Height + Taken(words.Detail) + Taken(words.Creator);
        var y = top + Math.Max(0, (bottom - top - used) / 2);
        y = Put(words.Title, Color.White, y);
        if (words.Detail != null) y = Put(words.Detail, palette.Warm, y + Gap);
        if (words.Creator != null) Put(words.Creator, palette.Bright, y + Gap);

        float Put(Piece piece, Color color, float at)
        {
            piece.Options.Origin = new PointF(Width / 2f, at);
            canvas.DrawText(piece.Options, piece.Text, Brushes.Solid(color), null);
            return at + piece.Height;
        }
    }

    private static void DrawMark(DrawingCanvas canvas, float middle, float size)
    {
        var mark = new PathBuilder();
        mark.AddPolygon(new[] { (6f, 8f), (18f, 8f), (32f, 40f), (46f, 8f), (58f, 8f), (32f, 60f) }
            .Select(point => new PointF(Width / 2f + (point.Item1 - 32f) / 52f * size, middle + (point.Item2 - 34f) / 52f * size))
            .ToArray());
        canvas.Fill(Brushes.Solid(Color.ParseHex("#f5a33b")), mark.Build());
    }

    private const float Gap = 24f;

    private static float Taken(Piece? piece) => piece == null ? 0 : piece.Height + Gap;

    private static float LineHeight(float size) => size * 1.22f;

    private static string Tidy(string? text)
    {
        var tidy = string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return tidy.Length <= LongestText ? tidy : Shorten(tidy);
    }

    private static string Shorten(string text)
    {
        var space = text.LastIndexOf(' ', LongestText);
        return text[..(space > 0 ? space : LongestText)];
    }

    private sealed record Piece(string Text, RichTextOptions Options, float Height);

    private sealed record Lettering(Piece Title, Piece? Detail, Piece? Creator);
}

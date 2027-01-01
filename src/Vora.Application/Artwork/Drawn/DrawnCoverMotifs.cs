using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;

namespace Vora.Application.Artwork.Drawn;

internal static class DrawnCoverMotifs
{
    public static void Draw(DrawingCanvas canvas, DrawnCover cover, DrawnCoverPalette palette, RectangleF space, Random chance)
    {
        switch (cover.Kind)
        {
            case DrawnCoverKind.Audiobook:
                DrawSoundWave(canvas, palette, space, chance);
                break;
            case DrawnCoverKind.Comic:
                DrawBurst(canvas, palette, space, chance);
                break;
            default:
                DrawPages(canvas, palette, space, chance);
                break;
        }
    }

    private static void DrawPages(DrawingCanvas canvas, DrawnCoverPalette palette, RectangleF space, Random chance)
    {
        const int leaves = 7;
        var spine = new Vector2(space.Left + space.Width / 2, space.Bottom);
        var length = space.Height * 0.98f;
        var spread = 0.95f + chance.NextSingle() * 0.25f;
        foreach (var side in (int[])[-1, 1])
        {
            for (var leaf = leaves - 1; leaf >= 0; leaf--)
            {
                var share = (leaf + 1f) / leaves;
                var angle = side * share * spread;
                var tip = spine + new Vector2(MathF.Sin(angle), -MathF.Cos(angle)) * length * (1f - 0.10f * share);
                var bend = spine + new Vector2(MathF.Sin(angle * 0.25f), -MathF.Cos(angle * 0.25f)) * length * 0.62f;
                var under = spine + new Vector2(MathF.Sin(angle * 1.35f), -MathF.Cos(angle * 1.35f)) * length * 0.40f;
                var page = new PathBuilder();
                page.MoveTo(spine);
                page.QuadraticBezierTo(bend, tip);
                page.QuadraticBezierTo(under, spine);
                page.CloseFigure();
                var tint = leaf % 2 == 0 ? palette.Bright : palette.Warm;
                canvas.Fill(Brushes.Solid(tint.WithAlpha(0.30f + 0.55f * (1f - share))), page.Build());
            }
        }
        canvas.Fill(Brushes.Solid(palette.Warm), new EllipsePolygon(spine.X, space.Top + space.Height * 0.02f, space.Height * 0.035f));
    }

    private static void DrawSoundWave(DrawingCanvas canvas, DrawnCoverPalette palette, RectangleF space, Random chance)
    {
        const int bars = 15;
        var pitch = space.Width / bars;
        var width = pitch * 0.56f;
        var middle = space.Top + space.Height / 2;
        for (var bar = 0; bar < bars; bar++)
        {
            var distance = MathF.Abs(bar - (bars - 1) / 2f) / ((bars - 1) / 2f);
            var height = MathF.Max(width, space.Height * (1.02f - 0.72f * distance) * (0.5f + 0.5f * chance.NextSingle()));
            var left = space.Left + bar * pitch + (pitch - width) / 2;
            var color = bar % 4 == 2 ? palette.Warm : palette.Bright;
            var shape = new PathBuilder().AddRoundedRectangle(new RectangleF(left, middle - height / 2, width, height), width / 2).Build();
            canvas.Fill(Brushes.Solid(color.WithAlpha(1f - 0.5f * distance)), shape);
        }
    }

    private static void DrawBurst(DrawingCanvas canvas, DrawnCoverPalette palette, RectangleF space, Random chance)
    {
        var center = new Vector2(space.Left + space.Width / 2, space.Top + space.Height / 2);
        const float step = 34f;
        for (var row = 0; row * step < space.Height * 1.9f; row++)
        {
            for (var column = -1; column * step < space.Width * 1.5f; column++)
            {
                var dot = new Vector2(space.Left - space.Width * 0.25f + column * step + (row % 2) * step / 2, space.Top - space.Height * 0.45f + row * step);
                var near = 1f - Vector2.Distance(dot, center) / (space.Width * 0.82f);
                if (near > 0.05f) canvas.Fill(Brushes.Solid(palette.Bright.WithAlpha(0.5f)), new EllipsePolygon(dot.X, dot.Y, step * 0.5f * near));
            }
        }
        var turn = chance.NextSingle() * MathF.PI;
        canvas.Fill(Brushes.Solid(palette.Bottom.WithAlpha(0.9f)), Star(center + new Vector2(10, 14), space.Height * 0.56f, turn, chance.Next(12, 15)));
        var spikes = chance.Next(11, 15);
        canvas.Fill(Brushes.Solid(palette.Warm), Star(center, space.Height * 0.54f, turn, spikes));
        canvas.Fill(Brushes.Solid(palette.Bright), Star(center, space.Height * 0.37f, turn + 0.2f, spikes));
        canvas.Fill(Brushes.Solid(Color.White.WithAlpha(0.92f)), Star(center, space.Height * 0.20f, turn + 0.4f, spikes));
    }

    private static IPath Star(Vector2 center, float radius, float turn, int spikes)
    {
        var points = Enumerable.Range(0, spikes * 2)
            .Select(index =>
            {
                var angle = turn + index * MathF.PI / spikes;
                var reach = index % 2 == 0 ? radius : radius * 0.66f;
                return (PointF)(center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * reach);
            })
            .ToArray();
        return new Polygon(points);
    }
}

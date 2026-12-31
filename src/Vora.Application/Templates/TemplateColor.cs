using System.Globalization;
using System.Text.RegularExpressions;

namespace Vora.Application.Templates;

/// <summary>The color forms every client can read, and how well two of them read on each other.</summary>
public static partial class TemplateColor
{
    public const string Expected = "a #hex, rgb() or rgba() color";

    public static bool IsValid(string value) => ColorPattern().IsMatch(value.Trim());

    /// <summary>WCAG contrast from 1 to 21, or null when either color cannot be read or the background is see-through.</summary>
    public static double? Contrast(string? text, string? background)
    {
        if (Parse(text) is not { } front || Parse(background) is not { A: >= 1 } back) return null;
        var blended = new Rgba(Blend(front.R, back.R, front.A), Blend(front.G, back.G, front.A), Blend(front.B, back.B, front.A), 1);
        var (a, b) = (Luminance(blended), Luminance(back));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>A solid color with <paramref name="share"/> of <paramref name="added"/> in it, or null when either cannot be read.</summary>
    public static string? Mix(string? color, string? added, double share)
    {
        if (Parse(color) is not { } back || Parse(added) is not { } front) return null;
        static int Byte(double channel) => (int)Math.Round(channel * 255);
        return $"rgb({Byte(Blend(front.R, back.R, share))}, {Byte(Blend(front.G, back.G, share))}, {Byte(Blend(front.B, back.B, share))})";
    }

    private static Rgba? Parse(string? value)
    {
        if (value == null || !IsValid(value)) return null;
        value = value.Trim();
        if (value[0] == '#')
        {
            var hex = value[1..];
            if (hex.Length <= 4) hex = string.Concat(hex.Select(c => new string(c, 2)));
            double Channel(int index) => int.Parse(hex.AsSpan(index * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return new Rgba(Channel(0), Channel(1), Channel(2), hex.Length == 8 ? Channel(3) : 1);
        }

        var parts = value[(value.IndexOf('(') + 1)..^1].Split(',')
            .Select(part => double.Parse(part.Trim(), CultureInfo.InvariantCulture)).ToArray();
        return new Rgba(Math.Min(parts[0], 255) / 255, Math.Min(parts[1], 255) / 255, Math.Min(parts[2], 255) / 255,
            parts.Length == 4 ? Math.Min(parts[3], 1) : 1);
    }

    private static double Blend(double front, double back, double alpha) => front * alpha + back * (1 - alpha);

    private static double Luminance(Rgba color) => 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);

    private static double Linear(double channel) => channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);

    private readonly record struct Rgba(double R, double G, double B, double A);

    [GeneratedRegex(@"^(#([0-9a-fA-F]{3}|[0-9a-fA-F]{4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})|rgba?\(\s*[0-9]{1,3}\s*,\s*[0-9]{1,3}\s*,\s*[0-9]{1,3}\s*(,\s*([0-9]*\.)?[0-9]+\s*)?\))\z")]
    private static partial Regex ColorPattern();
}

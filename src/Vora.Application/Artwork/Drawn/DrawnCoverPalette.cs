using System.Security.Cryptography;
using System.Text;
using SixLabors.ImageSharp;

namespace Vora.Application.Artwork.Drawn;

internal sealed record DrawnCoverPalette(Color Top, Color Bottom, Color Bright, Color Warm)
{
    private static readonly DrawnCoverPalette[] All =
    [
        From("#1d3f72", "#070f22", "#6fb1ff", "#ffc46b"),
        From("#5a1f3d", "#170610", "#ff7fa6", "#ffc98a"),
        From("#14564d", "#04161a", "#5fe0bf", "#f6cf72"),
        From("#4a2a7d", "#10071f", "#b892ff", "#ff9fb4"),
        From("#74331a", "#1b0905", "#ff9a5c", "#ffd98a"),
        From("#1f5a37", "#05170d", "#86dd7d", "#f4dd7c"),
        From("#76212a", "#1c0508", "#ff7d73", "#ffc673"),
        From("#175a78", "#04151f", "#64d3f5", "#ffb27d"),
        From("#5d4a16", "#171103", "#f2c94c", "#ff9d6b"),
        From("#3b4358", "#0b0e16", "#aebfe6", "#f5b66f")
    ];

    public static DrawnCoverPalette For(DrawnCover cover)
    {
        var seed = SHA256.HashData(Encoding.UTF8.GetBytes((cover.Creator ?? cover.Title).ToUpperInvariant()));
        return All[seed[0] % All.Length];
    }

    private static DrawnCoverPalette From(string top, string bottom, string bright, string warm) =>
        new(Color.ParseHex(top), Color.ParseHex(bottom), Color.ParseHex(bright), Color.ParseHex(warm));
}

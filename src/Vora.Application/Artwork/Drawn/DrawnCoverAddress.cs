using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Vora.Application.Artwork.Drawn;

public static class DrawnCoverAddress
{
    public const string Prefix = VoraPosterAddress.Prefix + "drawn/";
    public const string Extension = ".jpg";
    private const int VersionLength = 12;

    public static string For(Guid mediaItemId, string title) =>
        $"{Prefix}{mediaItemId:D}{Extension}?v={Version(title)}";

    public static bool Is([NotNullWhen(true)] string? address) =>
        address != null && address.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    public static bool TryParse(string? address, out Guid mediaItemId)
    {
        mediaItemId = Guid.Empty;
        if (!Is(address)) return false;

        var file = address[Prefix.Length..];
        var query = file.IndexOf('?');
        if (query >= 0) file = file[..query];

        return file.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)
            && Guid.TryParseExact(file[..^Extension.Length], "D", out mediaItemId);
    }

    private static string Version(string title) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(title)))[..VersionLength];
}

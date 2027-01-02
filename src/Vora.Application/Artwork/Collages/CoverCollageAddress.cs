using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Vora.Application.Artwork.Collages;

public sealed record CollageCover(Guid MediaItemId, string Url);

public static class CoverCollageAddress
{
    public const string Prefix = VoraPosterAddress.Prefix + "collage/";
    public const int MostCovers = 4;
    private const string Extension = ".jpg";
    private const char Separator = '-';
    private const int VersionLength = 12;

    public static string? For(IEnumerable<CollageCover> covers)
    {
        var used = covers.DistinctBy(cover => cover.Url).Take(MostCovers).ToList();
        if (used.Count < 2) return used.FirstOrDefault()?.Url;

        var version = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', used.Select(cover => cover.Url)))))[..VersionLength];
        return $"{Prefix}{string.Join(Separator, used.Select(cover => cover.MediaItemId.ToString("N")))}{Extension}?v={version}";
    }

    public static bool Is([NotNullWhen(true)] string? address) =>
        address != null && address.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    public static bool TryParse(string? address, out IReadOnlyList<Guid> mediaItemIds)
    {
        mediaItemIds = [];
        if (!Is(address)) return false;

        var file = address[Prefix.Length..];
        var query = file.IndexOf('?');
        if (query >= 0) file = file[..query];
        if (!file.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) return false;

        var names = file[..^Extension.Length].Split(Separator, MostCovers + 1);
        var ids = names.Select(name => Guid.TryParseExact(name, "N", out var id) ? id : Guid.Empty).Distinct().ToList();
        if (ids.Count != names.Length || ids.Count is < 2 or > MostCovers || ids.Contains(Guid.Empty)) return false;

        mediaItemIds = ids;
        return true;
    }
}

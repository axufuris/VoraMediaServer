using System.Security.Cryptography;
using System.Text;

namespace Vora.Application.Artwork.Collages;

public sealed record CoverCollage(bool IsSquare, IReadOnlyList<string> Covers)
{
    private const int DesignVersion = 1;

    public string CacheKey =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', [$"collage {DesignVersion} {IsSquare}", .. Covers]))));
}

using System.Security.Cryptography;
using System.Text;

namespace Vora.Application.Artwork.Drawn;

public enum DrawnCoverKind
{
    EBook,
    Audiobook,
    Comic
}

public sealed record DrawnCover(DrawnCoverKind Kind, string Title, string? Detail, string? Creator)
{
    private const int DesignVersion = 1;

    public string CacheKey =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', DesignVersion, Kind, Title, Detail, Creator))));

    public static DrawnCover OfIssue(string seriesTitle, string issueTitle)
    {
        var detail = issueTitle.StartsWith(seriesTitle, StringComparison.OrdinalIgnoreCase)
            ? issueTitle[seriesTitle.Length..].TrimStart(' ', ':')
            : string.Empty;
        return detail.Length == 0
            ? new DrawnCover(DrawnCoverKind.Comic, issueTitle, null, null)
            : new DrawnCover(DrawnCoverKind.Comic, seriesTitle, detail, null);
    }
}

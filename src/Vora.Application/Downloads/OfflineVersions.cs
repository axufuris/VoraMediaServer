using System.Security.Cryptography;
using System.Text;

namespace Vora.Application.Downloads;

public static class OfflineVersions
{
    private const int Length = 16;

    public static string Of(params IEnumerable<OfflinePart> parts) => Hash(string.Join('|', parts.Select(p => $"{p.Id:N}:{p.SizeBytes}")));

    public static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..Length];

    public static bool IsCurrent(string? version, IReadOnlyList<OfflinePart> parts) =>
        version == null || parts.Any(part => Of(part) == version) || Of(InOrder(parts)) == version;

    public static IEnumerable<OfflinePart> InOrder(IEnumerable<OfflinePart> parts) => parts.OrderBy(p => p.Id);
}

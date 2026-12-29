using System.Security.Cryptography;
using System.Text;

namespace Vora.Application.Integrations;

public static class ApiKeyFormat
{
    public const string Marker = "vora_";
    public const int PrefixLength = 12;

    private const int RandomBytes = 32;

    public static string NewKey() => Marker + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(RandomBytes));

    public static string PrefixOf(string key) => key.Length <= PrefixLength ? key : key[..PrefixLength];

    public static string Hash(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key.Trim())));

    public static bool LooksLikeKey(string? presented) =>
        !string.IsNullOrWhiteSpace(presented)
        && presented.Trim().StartsWith(Marker, StringComparison.Ordinal)
        && presented.Trim().Length == Marker.Length + RandomBytes * 2;
}

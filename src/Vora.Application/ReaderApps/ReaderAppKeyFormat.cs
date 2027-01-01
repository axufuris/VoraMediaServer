using System.Security.Cryptography;
using System.Text;

namespace Vora.Application.ReaderApps;

public static class ReaderAppKeyFormat
{
    public const int PrefixLength = 5;

    private const int Groups = 4;
    private const int GroupLength = 5;
    private const int DigestLength = 32;
    private const string Letters = "abcdefghjkmnpqrstuvwxyz23456789";

    public static string NewKey() =>
        string.Join('-', Enumerable.Range(0, Groups).Select(_ => RandomNumberGenerator.GetString(Letters, GroupLength)));

    public static string PrefixOf(string key) => key[..PrefixLength];

    public static string DigestOf(string key) => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(key.Trim())));

    public static bool IsDigest(string? value) => value is { Length: DigestLength } && value.All(char.IsAsciiHexDigit);

    public static string HashOfDigest(string digest) => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(digest.ToLowerInvariant())));
}

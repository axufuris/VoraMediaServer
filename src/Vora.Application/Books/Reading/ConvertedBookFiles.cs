using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Vora.Application.Books.Reading;

public static partial class ConvertedBookFiles
{
    public static string NameFor(string bookPath) => Hash(bookPath);

    public static string? BookIn(string fileName) =>
        ConvertedName().Match(fileName) is { Success: true } match ? match.Groups["Book"].Value : null;

    internal static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32];

    [GeneratedRegex(@"^(?<Book>[0-9a-f]{32})-[0-9a-f]{32}\.epub$", RegexOptions.IgnoreCase)]
    private static partial Regex ConvertedName();
}

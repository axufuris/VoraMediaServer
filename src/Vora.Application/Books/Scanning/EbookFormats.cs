namespace Vora.Application.Books.Scanning;

public static class EbookFormats
{
    private const int AfterEveryReadableFormat = 10;

    public static int Rank(string filePath) => Path.GetExtension(filePath).ToLowerInvariant() switch
    {
        ".epub" => 1,
        ".azw3" or ".kf8" => 2,
        _ => 3
    };

    public static int Order(string container, bool isProtected) =>
        (container switch { "epub" => 1, "azw3" => 2, _ => 3 }) + (isProtected ? AfterEveryReadableFormat : 0);
}

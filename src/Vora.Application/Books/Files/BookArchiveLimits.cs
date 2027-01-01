namespace Vora.Application.Books.Files;

public sealed record BookArchiveLimits
{
    public static BookArchiveLimits Default { get; } = new();

    public int MaxEntries { get; init; } = 20_000;
    public long MaxTotalBytes { get; init; } = 4L * 1024 * 1024 * 1024;
    public long MaxEntryBytes { get; init; } = 512L * 1024 * 1024;
    public int MaxCompressionRatio { get; init; } = 200;
    public long RatioCheckedFromBytes { get; init; } = 8L * 1024 * 1024;
    public int MaxXmlBytes { get; init; } = 32 * 1024 * 1024;
    public int MaxXmlDepth { get; init; } = 256;
    public long MaxImagePixels { get; init; } = 100_000_000;
}

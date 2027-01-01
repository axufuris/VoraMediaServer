using Vora.Application.Books.Files;

namespace Vora.Application.Comics;

public sealed record ComicLimits
{
    public static ComicLimits Default { get; } = new();

    public int MaxEntries { get; init; } = 10_000;
    public int MaxPages { get; init; } = 5_000;
    public long MaxTotalBytes { get; init; } = 4L * 1024 * 1024 * 1024;
    public long MaxPageBytes { get; init; } = 128L * 1024 * 1024;
    public int MaxCompressionRatio { get; init; } = 200;
    public long RatioCheckedFromBytes { get; init; } = 8L * 1024 * 1024;
    public int MaxInfoBytes { get; init; } = 4 * 1024 * 1024;
    public long MaxImagePixels { get; init; } = 100_000_000;
    public TimeSpan ExtractionTimeLimit { get; init; } = TimeSpan.FromMinutes(10);

    internal BookArchiveLimits ForBookArchive() => new()
    {
        MaxEntries = MaxEntries,
        MaxTotalBytes = MaxTotalBytes,
        MaxEntryBytes = MaxPageBytes,
        MaxCompressionRatio = MaxCompressionRatio,
        RatioCheckedFromBytes = RatioCheckedFromBytes,
        MaxXmlBytes = MaxInfoBytes,
        MaxImagePixels = MaxImagePixels
    };
}

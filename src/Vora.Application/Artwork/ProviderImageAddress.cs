namespace Vora.Application.Artwork;

public static class ProviderImageAddress
{
    private const string TmdbImages = "https://image.tmdb.org/t/p/";
    private const string TmdbFullSize = "original";

    public static string AtFullSize(string url) =>
        SizeSegment(url) is { } size && !string.Equals(size, TmdbFullSize, StringComparison.OrdinalIgnoreCase)
            ? $"{TmdbImages}{TmdbFullSize}{url.Substring(TmdbImages.Length + size.Length)}"
            : url;

    public static bool SameImage(string? first, string? second) =>
        first is null || second is null
            ? first == second
            : string.Equals(AtFullSize(first), AtFullSize(second), StringComparison.Ordinal);

    public static bool Larger(string candidate, string current) => Width(candidate) > Width(current);

    private static int Width(string url) =>
        SizeSegment(url) switch
        {
            null => 0,
            var size when string.Equals(size, TmdbFullSize, StringComparison.OrdinalIgnoreCase) => int.MaxValue,
            var size when size.Length > 1 && int.TryParse(size.AsSpan(1), out var pixels) => pixels,
            _ => 0
        };

    private static string? SizeSegment(string url)
    {
        if (!url.StartsWith(TmdbImages, StringComparison.OrdinalIgnoreCase)) return null;

        var slashIndex = url.IndexOf('/', TmdbImages.Length);
        return slashIndex > TmdbImages.Length ? url.Substring(TmdbImages.Length, slashIndex - TmdbImages.Length) : null;
    }
}

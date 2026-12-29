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

    public static bool Larger(string candidate, string current) =>
        IsFullSize(candidate) ? !IsFullSize(current) : !IsFullSize(current) && Width(candidate) > Width(current);

    private static bool IsFullSize(string url) =>
        string.Equals(SizeSegment(url), TmdbFullSize, StringComparison.OrdinalIgnoreCase);

    private static int? Width(string url) =>
        SizeSegment(url) switch
        {
            null => 0,
            var size when size.Length > 1 && (size[0] == 'w' || size[0] == 'W') && int.TryParse(size.AsSpan(1), out var pixels) => pixels,
            _ => null
        };

    private static string? SizeSegment(string url)
    {
        if (!url.StartsWith(TmdbImages, StringComparison.OrdinalIgnoreCase)) return null;

        var slashIndex = url.IndexOf('/', TmdbImages.Length);
        return slashIndex > TmdbImages.Length ? url.Substring(TmdbImages.Length, slashIndex - TmdbImages.Length) : null;
    }
}

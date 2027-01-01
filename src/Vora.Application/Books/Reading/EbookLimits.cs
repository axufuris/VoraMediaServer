namespace Vora.Application.Books.Reading;

internal static class EbookLimits
{
    public const int LongestResource = 64 * 1024 * 1024;
    public const int LongestStyle = 8 * 1024 * 1024;
    public const int BytesPerPosition = 1024;
    public const int MostNarrationItems = 500_000;
    public const long MostNarrationBytes = 4L * 1024 * 1024 * 1024;
}

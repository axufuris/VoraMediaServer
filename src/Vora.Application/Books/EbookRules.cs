using System.Text.Json;

namespace Vora.Application.Books;

public static class EbookRules
{
    public const double FinishedFrom = 0.97;
    public const double ReadingAgainFrom = 0.02;
    public const double PeekBefore = 0.001;
    private const double MostSecondsAgo = 366 * 24 * 60 * 60;

    public const int LongestLocator = 8000;

    public static bool IsLocator(string? locator)
    {
        if (string.IsNullOrWhiteSpace(locator) || locator.Length > LongestLocator) return false;
        try
        {
            using var json = JsonDocument.Parse(locator);
            return json.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static DateTime ReadAt(double? secondsAgo, DateTime now) =>
        secondsAgo is > 0 and < MostSecondsAgo ? now.AddSeconds(-secondsAgo.Value) : now;

    public static double Progress(double progress) => double.IsFinite(progress) ? Math.Clamp(progress, 0, 1) : 0;

    public static bool SavesNothing(double progress, bool hasPlace, bool isFinished) =>
        isFinished ? progress < ReadingAgainFrom : !hasPlace && progress < PeekBefore;
}

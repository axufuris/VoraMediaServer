using System.Text.Json;
using Vora.Application.Logging;

namespace Vora.Application.Books.Activity;

/// <summary>The parts of a locator that say where a reader is. The words it quotes from the book are never taken over.</summary>
public sealed record EbookPlaceSummary(string? Href, string? Chapter, int? Position, double? ChapterProgress)
{
    private const int Longest = 200;

    public static EbookPlaceSummary? Of(string? locator)
    {
        if (!EbookRules.IsLocator(locator) || locator == null) return null;
        using var json = JsonDocument.Parse(locator);
        var root = json.RootElement;
        var place = root.TryGetProperty("locations", out var locations) && locations.ValueKind == JsonValueKind.Object ? locations : default;
        return new EbookPlaceSummary(
            Text(root, "href"),
            Text(root, "title"),
            Number(place, "position") is { } position and >= 1 and <= int.MaxValue ? (int)position : null,
            Number(place, "progression") is { } progression and >= 0 and <= 1 ? progression : null);
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && LogValue.SingleLine(value.GetString()).Trim() is { Length: > 0 } text
            ? text.Length > Longest ? text[..Longest] : text
            : null;

    private static double? Number(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) ? number : null;
}

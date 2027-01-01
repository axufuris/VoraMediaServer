using System.Globalization;
using System.Text.Json;

namespace Vora.Application.Books.Reading;

public static class BookPagePlaces
{
    public const string PdfType = "application/pdf";
    private const string Href = "book.pdf";

    public static string LocatorFor(int pageIndex, double progress) => JsonSerializer.Serialize(new
    {
        href = Href,
        type = PdfType,
        title = string.Create(CultureInfo.InvariantCulture, $"Page {pageIndex + 1}"),
        locations = new { position = pageIndex + 1, totalProgression = progress }
    });

    public static int? PageIn(string? locator)
    {
        if (string.IsNullOrWhiteSpace(locator)) return null;
        try
        {
            using var json = JsonDocument.Parse(locator);
            return json.RootElement is { ValueKind: JsonValueKind.Object } root
                && root.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == PdfType
                && root.TryGetProperty("locations", out var locations) && locations.ValueKind == JsonValueKind.Object
                && locations.TryGetProperty("position", out var position) && position.ValueKind == JsonValueKind.Number
                && position.TryGetInt32(out var page) && page >= 1
                ? page - 1
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static int PageFor(string? locator, double progress, int pages) =>
        Math.Clamp(PageIn(locator) ?? (int)Math.Round(EbookRules.Progress(progress) * (pages - 1)), 0, Math.Max(0, pages - 1));
}

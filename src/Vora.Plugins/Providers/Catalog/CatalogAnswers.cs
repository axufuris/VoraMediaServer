using System.Globalization;
using System.Text.Json;
using Vora.Plugins.Dtos;

namespace Vora.Plugins.Providers.Catalog;

internal static class CatalogAnswers
{
    public static CatalogAnswer<TOut> Without<TIn, TOut>(this CatalogAnswer<TIn> answer) where TIn : class where TOut : class =>
        answer.Status == CatalogStatus.Unavailable
            ? CatalogAnswer<TOut>.Unavailable(answer.Problem, answer.RetryAtUtc)
            : CatalogAnswer<TOut>.NotFound();

    public static CatalogAnswer<TOut> Map<TIn, TOut>(this CatalogAnswer<TIn> answer, Func<TIn, TOut?> read) where TIn : class where TOut : class
    {
        if (answer.Value == null) return answer.Without<TIn, TOut>();
        return read(answer.Value) is { } value ? CatalogAnswer<TOut>.Found(value) : CatalogAnswer<TOut>.NotFound();
    }
}

internal static class CatalogJsonExtensions
{
    public static JsonElement? Child(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var child) && child.ValueKind != JsonValueKind.Null ? child : null;

    public static string? Text(this JsonElement element, string name) => element.Child(name) is { } child ? child.AsText() : null;

    public static string? AsText(this JsonElement element)
    {
        var text = element.ValueKind switch
        {
            JsonValueKind.String => element.GetString()?.Trim(),
            JsonValueKind.Number => element.GetRawText(),
            _ => null,
        };
        return string.IsNullOrEmpty(text) ? null : text;
    }

    public static int? Whole(this JsonElement element, string name) =>
        element.Decimal(name) is { } value && value is >= int.MinValue and <= int.MaxValue ? (int)value : null;

    public static double? Decimal(this JsonElement element, string name) =>
        double.TryParse(element.Text(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed) ? parsed : null;

    public static bool? Flag(this JsonElement element, string name) => element.Child(name)?.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null,
    };

    public static IEnumerable<JsonElement> Items(this JsonElement element, string name) =>
        element.Child(name) is { ValueKind: JsonValueKind.Array } child ? child.EnumerateArray() : [];

    public static IEnumerable<string> Texts(this JsonElement element, string name) =>
        element.Items(name).Select(item => item.AsText()).OfType<string>();

    public static DateOnly? Date(this JsonElement element, string name) =>
        element.Text(name) is { Length: >= 10 } text && DateOnly.TryParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
}

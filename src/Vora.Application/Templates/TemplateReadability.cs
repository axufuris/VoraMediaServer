using System.Text.Json;

namespace Vora.Application.Templates;

/// <summary>Points out text that would be hard to read. A warning, never a reason to reject a template.</summary>
public static class TemplateReadability
{
    private const double SmallestContrast = 3;

    private static readonly (string Text, string Background, string Meaning)[] Pairs =
    [
        ("tokens.colors.textPrimary", "tokens.colors.bgCanvas", "main text on the page"),
        ("tokens.colors.textPrimary", "tokens.colors.bgSurface", "main text on panels"),
        ("tokens.colors.textSecondary", "tokens.colors.bgCanvas", "secondary text on the page"),
        ("tokens.colors.accentContrast", "tokens.colors.accent500", "text on the accent color"),
        ("style.buttons.text", "style.buttons.fill", "button text"),
        ("style.buttons.highlightText", "style.buttons.highlight", "text on a highlighted button"),
        ("style.tabs.text", "style.tabs.fill", "the open tab's text"),
        ("style.tabs.highlightText", "style.tabs.highlight", "text on a highlighted tab"),
        ("style.banner.text", "style.banner.fill", "the banner's message"),
    ];

    public static IReadOnlyList<string> FindWarnings(JsonElement manifest) => Pairs
        .Where(pair => TemplateColor.Contrast(Read(manifest, pair.Text), Read(manifest, pair.Background)) < SmallestContrast)
        .Select(pair => $"{char.ToUpperInvariant(pair.Meaning[0])}{pair.Meaning[1..]} would be hard to read")
        .ToList();

    private static string? Read(JsonElement manifest, string path)
    {
        var value = manifest;
        foreach (var name in path.Split('.'))
        {
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(name, out value)) return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }
}

using System.Text.Json;

namespace Vora.Application.Templates;

/// <summary>Points out text that would be hard to read. A warning, never a reason to reject a template.</summary>
public static class TemplateReadability
{
    private const double SmallestContrast = 3;
    private const double TintedGlassAccent = 0.34;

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
        ("style.fields.text", "style.fields.fill", "text in a field"),
        ("style.sidebar.text", "style.sidebar.fill", "the menu's text"),
        ("style.sidebar.openText", "style.sidebar.openFill", "the open page's name in the menu"),
        ("style.topBar.text", "style.topBar.fill", "the top bar's text"),
        ("style.banner.text", "style.banner.fill", "the banner's message"),
    ];

    public static IReadOnlyList<string> FindWarnings(JsonElement manifest) => Pairs
        .Select(pair => (pair.Text, Background: Read(manifest, pair.Background), pair.Meaning))
        .Append((Text: "tokens.colors.textSecondary", Background: TintedGlass(manifest), Meaning: "secondary text on tinted glass"))
        .Where(pair => TemplateColor.Contrast(Read(manifest, pair.Text), pair.Background) < SmallestContrast)
        .Select(pair => $"{char.ToUpperInvariant(pair.Meaning[0])}{pair.Meaning[1..]} would be hard to read")
        .ToList();

    private static string? TintedGlass(JsonElement manifest) => Read(manifest, "style.surfaces.look") == "tinted"
        ? TemplateColor.Mix(Read(manifest, "tokens.colors.bgSurface"), Read(manifest, "tokens.colors.accent500"), TintedGlassAccent)
        : null;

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

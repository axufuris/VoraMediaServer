using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vora.Application.Templates;

public static partial class TemplateManifestValidator
{
    private static readonly string[] OptionalTokenGroups = ["typography", "radii", "shadows", "motion", "layout", "misc"];

    public static bool IsValidId(string id) => IdPattern().IsMatch(id);

    public static string? FindProblem(JsonElement manifest, IReadOnlySet<string> builtInIds, string noun = "template")
    {
        var id = manifest.GetProperty("id").GetString()!;
        if (!IsValidId(id)) return $"id '{id}' may only use letters, numbers, dots, dashes and underscores, at most 64 of them";

        if (manifest.TryGetProperty("extends", out var parent) && parent.ValueKind != JsonValueKind.Null
            && (parent.ValueKind != JsonValueKind.String || !builtInIds.Contains(parent.GetString()!)))
        {
            return $"'extends' must name a built-in {noun}";
        }

        if (!manifest.TryGetProperty("tokens", out var tokens) || tokens.ValueKind != JsonValueKind.Object)
        {
            return "missing or invalid 'tokens' block";
        }

        if (!tokens.TryGetProperty("colors", out var colors) || colors.ValueKind != JsonValueKind.Object)
        {
            return "missing or invalid 'tokens.colors' block";
        }

        return FindBadValue("colors", colors, TemplateColor.IsValid, TemplateColor.Expected)
            ?? OptionalTokenGroups.Select(group => FindGroupProblem(tokens, group)).FirstOrDefault(problem => problem != null)
            ?? FindBackgroundProblem(manifest, noun)
            ?? TemplateStyle.FindProblem(manifest);
    }

    private static string? FindGroupProblem(JsonElement tokens, string group)
    {
        if (!tokens.TryGetProperty(group, out var values)) return null;
        if (values.ValueKind != JsonValueKind.Object) return $"invalid 'tokens.{group}' block";

        return group switch
        {
            "misc" => FindBadValue(group, values, TemplateColor.IsValid, TemplateColor.Expected),
            "radii" => FindBadValue(group, values, value => SizePattern().IsMatch(value.Trim()), "a size such as 8px"),
            _ => FindBadValue(group, values, null, "text"),
        };
    }

    private static string? FindBackgroundProblem(JsonElement manifest, string noun)
    {
        if (!manifest.TryGetProperty("backgrounds", out var backgrounds) || backgrounds.ValueKind == JsonValueKind.Null) return null;
        if (backgrounds.ValueKind != JsonValueKind.Object) return "'backgrounds' must be a block";

        foreach (var slot in backgrounds.EnumerateObject().Where(slot => slot.Value.ValueKind != JsonValueKind.Null))
        {
            if (slot.Value.ValueKind != JsonValueKind.Object
                || !slot.Value.TryGetProperty("image", out var image) || image.ValueKind != JsonValueKind.String
                || !ImagePattern().IsMatch(image.GetString()!.Trim()))
            {
                return $"'backgrounds.{slot.Name}.image' must be a file in the {noun}'s assets folder or an https address";
            }

            if (slot.Value.TryGetProperty("tint", out var tint) && tint.ValueKind != JsonValueKind.Null
                && (tint.ValueKind != JsonValueKind.String || !TemplateColor.IsValid(tint.GetString()!)))
            {
                return $"'backgrounds.{slot.Name}.tint' must be {TemplateColor.Expected}";
            }
        }

        return null;
    }

    private static string? FindBadValue(string group, JsonElement values, Func<string, bool>? isValid, string expected)
    {
        foreach (var value in values.EnumerateObject())
        {
            if (value.Value.ValueKind != JsonValueKind.String || (isValid != null && !isValid(value.Value.GetString()!)))
            {
                return $"'tokens.{group}.{value.Name}' must be {expected}";
            }
        }

        return null;
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}\z")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^(https://[^\s""()\\]+|data:image/[^\s""()\\]+|(?!.*\.\.)[A-Za-z0-9._-][A-Za-z0-9._/-]*)\z", RegexOptions.IgnoreCase)]
    private static partial Regex ImagePattern();

    [GeneratedRegex(@"^(0|([0-9]*\.)?[0-9]+(px|rem))\z")]
    private static partial Regex SizePattern();
}

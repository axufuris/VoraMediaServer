using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vora.Application.Templates;

/// <summary>
/// The optional <c>style</c> block of a template: shapes, sizes, navigation, glass and holiday extras, as plain choices and
/// numbers every client can read. Numbers are clamped to a safe range; anything else wrong is a problem.
/// </summary>
public static class TemplateStyle
{
    private static readonly string[] PosterSizes = ["small", "medium", "large"];
    private static readonly string[] PageSizes = ["compact", "normal", "large"];
    private const int LongestMessage = 40;
    private static readonly string[] LogoPictures = ["santa-hat", "pumpkin", "easter-egg", "fireworks", "shamrock", "leaf", "heart", "star"];
    private static readonly string[] ControlColors = ["fill", "text", "border", "highlight", "highlightText"];

    private static readonly Dictionary<string, (double Min, double Max)> GridColumns = new(StringComparer.Ordinal)
    {
        ["phone"] = (2, 5),
        ["tablet"] = (3, 8),
        ["tv"] = (3, 10),
        ["web"] = (3, 12),
    };

    private static readonly Dictionary<string, Dictionary<string, Setting>> Groups = new(StringComparer.Ordinal)
    {
        ["buttons"] = Controls("shape", ["square", "rounded", "pill"]),
        ["tabs"] = Controls("style", ["pill", "filled", "underline"]),
        ["cards"] = new(StringComparer.Ordinal)
        {
            ["radius"] = Setting.Number(0, 32),
            ["border"] = Setting.Color,
            ["highlight"] = Setting.Color,
            ["showTitles"] = Setting.Flag,
        },
        ["rows"] = new(StringComparer.Ordinal)
        {
            ["posterSize"] = Setting.Choice(PosterSizes),
            ["spacing"] = Setting.Number(4, 40),
            ["devices"] = Setting.Group(GridColumns.Keys.ToDictionary(device => device, _ => Setting.Group(new()
            {
                ["posterSize"] = Setting.Choice(PosterSizes),
            }))),
        },
        ["grids"] = new(StringComparer.Ordinal)
        {
            ["posterSize"] = Setting.Choice(PosterSizes),
            ["devices"] = Setting.Group(GridColumns.ToDictionary(device => device.Key, device => Setting.Group(new()
            {
                ["posterSize"] = Setting.Choice(PosterSizes),
                ["columns"] = Setting.WholeNumber(device.Value.Min, device.Value.Max),
            }))),
        },
        ["cast"] = Pictures(),
        ["extras"] = Pictures(),
        ["navigation"] = new(StringComparer.Ordinal)
        {
            ["placement"] = Setting.Choice("attached", "floating"),
            ["size"] = Setting.Choice("full", "icons"),
            ["autoHide"] = Setting.Flag,
            ["autoCollapse"] = Setting.Flag,
            ["radius"] = Setting.Number(0, 40),
        },
        ["fields"] = new(StringComparer.Ordinal)
        {
            ["radius"] = Setting.Number(0, 40),
            ["fill"] = Setting.Color,
            ["text"] = Setting.Color,
            ["border"] = Setting.Color,
        },
        ["sidebar"] = new(StringComparer.Ordinal)
        {
            ["fill"] = Setting.Color,
            ["text"] = Setting.Color,
            ["border"] = Setting.Color,
            ["openFill"] = Setting.Color,
            ["openText"] = Setting.Color,
        },
        ["topBar"] = new(StringComparer.Ordinal)
        {
            ["fill"] = Setting.Color,
            ["text"] = Setting.Color,
            ["border"] = Setting.Color,
        },
        ["page"] = new(StringComparer.Ordinal)
        {
            ["size"] = Setting.Choice(PageSizes),
        },
        ["surfaces"] = new(StringComparer.Ordinal)
        {
            ["look"] = Setting.Choice("solid", "frosted", "tinted"),
        },
        ["banner"] = new(StringComparer.Ordinal)
        {
            ["message"] = Setting.Text(LongestMessage),
            ["fill"] = Setting.Color,
            ["text"] = Setting.Color,
        },
        ["logo"] = new(StringComparer.Ordinal)
        {
            ["picture"] = Setting.Choice(LogoPictures),
            ["color"] = Setting.Color,
        },
    };

    private static Dictionary<string, Setting> Pictures() => new(StringComparer.Ordinal)
    {
        ["pictureSize"] = Setting.Choice(PosterSizes),
        ["devices"] = Setting.Group(GridColumns.Keys.ToDictionary(device => device, _ => Setting.Group(new()
        {
            ["pictureSize"] = Setting.Choice(PosterSizes),
        }))),
    };

    private static readonly Setting Root = Setting.Group(Groups.ToDictionary(group => group.Key, group => Setting.Group(group.Value)));

    public static string? FindProblem(JsonElement manifest) =>
        manifest.TryGetProperty("style", out var style) ? FindProblem("style", style, Root) : null;

    public static string Clamp(string manifestJson)
    {
        var manifest = JsonNode.Parse(manifestJson)!.AsObject();
        return manifest["style"] is JsonObject style && Clamp(style, Root) ? manifest.ToJsonString() : manifestJson;
    }

    private static string? FindProblem(string path, JsonElement value, Setting setting)
    {
        switch (setting.Kind)
        {
            case SettingKind.Group:
                if (value.ValueKind != JsonValueKind.Object) return $"'{path}' must be a block";
                return value.EnumerateObject()
                    .Where(child => setting.Children!.ContainsKey(child.Name))
                    .Select(child => FindProblem($"{path}.{child.Name}", child.Value, setting.Children![child.Name]))
                    .FirstOrDefault(problem => problem != null);
            case SettingKind.Choice:
                return value.ValueKind == JsonValueKind.String && setting.Choices!.Contains(value.GetString()!)
                    ? null
                    : $"'{path}' must be one of {string.Join(", ", setting.Choices!)}";
            case SettingKind.Color:
                return value.ValueKind == JsonValueKind.String && TemplateColor.IsValid(value.GetString()!)
                    ? null
                    : $"'{path}' must be {TemplateColor.Expected}";
            case SettingKind.Text:
                return value.ValueKind == JsonValueKind.String && value.GetString() is { } text && text.Length <= setting.Max && !text.Any(char.IsControl)
                    ? null
                    : $"'{path}' must be text of at most {setting.Max} characters, on one line";
            case SettingKind.Flag:
                return value.ValueKind is JsonValueKind.True or JsonValueKind.False ? null : $"'{path}' must be true or false";
            default:
                return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number)
                    ? null
                    : $"'{path}' must be a number";
        }
    }

    private static bool Clamp(JsonObject block, Setting setting)
    {
        var changed = false;
        foreach (var (name, child) in setting.Children!)
        {
            if (block[name] is not { } value) continue;

            if (child.Kind == SettingKind.Group)
            {
                changed |= Clamp(value.AsObject(), child);
            }
            else if (child.Kind is SettingKind.Number or SettingKind.WholeNumber)
            {
                var given = value.GetValue<double>();
                var kept = Math.Clamp(child.Kind == SettingKind.WholeNumber ? Math.Round(given) : given, child.Min, child.Max);
                if (kept.Equals(given)) continue;
                block[name] = kept;
                changed = true;
            }
        }

        return changed;
    }

    private static Dictionary<string, Setting> Controls(string choice, string[] choices)
    {
        var settings = new Dictionary<string, Setting>(StringComparer.Ordinal)
        {
            [choice] = Setting.Choice(choices),
            ["radius"] = Setting.Number(0, 40),
        };
        foreach (var color in ControlColors) settings[color] = Setting.Color;
        return settings;
    }

    private enum SettingKind { Group, Choice, Color, Flag, Text, Number, WholeNumber }

    private sealed record Setting(
        SettingKind Kind,
        IReadOnlyDictionary<string, Setting>? Children = null,
        string[]? Choices = null,
        double Min = 0,
        double Max = 0)
    {
        public static readonly Setting Color = new(SettingKind.Color);
        public static readonly Setting Flag = new(SettingKind.Flag);
        public static Setting Text(int longest) => new(SettingKind.Text, Max: longest);
        public static Setting Group(Dictionary<string, Setting> children) => new(SettingKind.Group, children);
        public static Setting Choice(params string[] choices) => new(SettingKind.Choice, Choices: choices);
        public static Setting Number(double min, double max) => new(SettingKind.Number, Min: min, Max: max);
        public static Setting WholeNumber(double min, double max) => new(SettingKind.WholeNumber, Min: min, Max: max);
    }
}

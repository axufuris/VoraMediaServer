using System.Text.Json.Nodes;

namespace Vora.Application.Themes;

public class ThemeMetaVM
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string? Author { get; init; }
    public string? Description { get; init; }
    public string? Preview { get; init; }
    public bool IsBuiltIn { get; init; }
    /// <summary>Changes with the theme's content. Null for a built-in theme.</summary>
    public string? Revision { get; init; }
}

public class AdminThemeVM
{
    public required ThemeMetaVM Theme { get; init; }
    /// <summary>False for the built-in themes, and for one in the app's own folder, which an update would undo.</summary>
    public required bool CanEdit { get; init; }
    public required IReadOnlyList<string> Warnings { get; init; }
    /// <summary>Null for a built-in theme, which the web app carries itself.</summary>
    public required JsonObject? Manifest { get; init; }
}

public record ActiveThemeVM(string ThemeId, string? Revision);

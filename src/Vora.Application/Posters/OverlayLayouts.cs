using System.Text.Json;
using Vora.Application.Posters.Dtos;
using Vora.Domain.Entities.Posters;

namespace Vora.Application.Posters;

public static class OverlayLayouts
{
    private static readonly JsonSerializerOptions ParseOptions = new() { PropertyNameCaseInsensitive = true };

    public static readonly IReadOnlyList<string> MediaTypes = ["Movie", "TvShow", "Season", "Episode"];

    public static List<OverlayElementDto>? Elements(string configurationJson) =>
        JsonSerializer.Deserialize<List<OverlayElementDto>>(configurationJson, ParseOptions);

    public static bool Draws(OverlayTemplate? template, string elementType)
    {
        if (template is null || string.IsNullOrWhiteSpace(template.ConfigurationJson)) return false;

        try
        {
            return Elements(template.ConfigurationJson)?.Any(element => element.Type == elementType) ?? false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static List<OverlayTemplate> InEffect(IEnumerable<OverlayTemplate> templates, Guid libraryId)
    {
        var all = templates.ToList();
        var forLibrary = all.Where(t => t.TargetLibraryId == null || t.TargetLibraryId == libraryId).ToList();
        return forLibrary.Count > 0
            ? forLibrary
            : all.Where(t => t.TargetLibraryId == Guid.Empty).ToList();
    }

    public static bool DrawnOn(IEnumerable<OverlayTemplate> inEffect, string mediaType, string elementType) =>
        Draws(For(inEffect, mediaType), elementType);

    public static Dictionary<string, DateTime> UpdatedAtByType(IReadOnlyCollection<OverlayTemplate> inEffect)
    {
        var updatedAt = new Dictionary<string, DateTime>();
        foreach (var type in MediaTypes)
        {
            if (For(inEffect, type) is { } template) updatedAt[type] = template.UpdatedAt;
        }
        return updatedAt;
    }

    public static OverlayTemplate? For(IEnumerable<OverlayTemplate> templates, string mediaType) =>
        templates
            .Where(t => t.TargetMediaType == mediaType)
            .OrderBy(t => t.TargetLibraryId == null || t.TargetLibraryId == Guid.Empty)
            .ThenBy(t => t.Id)
            .FirstOrDefault();
}

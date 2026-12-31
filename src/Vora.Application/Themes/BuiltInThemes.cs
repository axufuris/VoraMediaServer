using System.Text.Json.Nodes;
using Vora.Application.Templates;

namespace Vora.Application.Themes;

/// <summary>
/// The values of the admin themes built into the web app, so a theme made from one can hold them itself.
/// The files repeat <c>src/Vora.Web/src/theme/themes</c>, and a web test fails when they differ.
/// </summary>
public static class BuiltInThemes
{
    public const string Fallback = "vora-dark";

    public static readonly IReadOnlySet<string> Ids = new HashSet<string>(StringComparer.Ordinal) { Fallback, "vora-light", "vora-ocean" };

    /// <summary>Fills in what the manifest leaves out and takes out the <c>extends</c> link. A manifest the checks will refuse is left for them.</summary>
    public static void CopyInto(JsonObject manifest)
    {
        var parentId = manifest["extends"] is JsonValue link && link.TryGetValue<string>(out var text) ? text : null;
        if (manifest["extends"] != null && (parentId == null || !Ids.Contains(parentId))) return;
        if (manifest["tokens"] is not JsonObject tokens) return;

        var parent = JsonNode.Parse(TemplateFiles.ReadResource($"BuiltInThemes/{parentId ?? Fallback}/{TemplateFiles.Manifest}"))!.AsObject();
        AddMissingGroups(tokens, parent["tokens"]!.AsObject());
        if (manifest["style"] == null) manifest["style"] = new JsonObject();
        if (manifest["style"] is JsonObject style) AddMissingGroups(style, parent["style"]!.AsObject());
        manifest.Remove("extends");
    }

    private static void AddMissingGroups(JsonObject owner, JsonObject groups)
    {
        foreach (var (group, values) in groups) BuiltInTemplates.AddMissing(owner, group, values!.AsObject());
    }
}

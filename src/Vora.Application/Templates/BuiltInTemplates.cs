using System.Text.Json.Nodes;

namespace Vora.Application.Templates;

/// <summary>
/// The values of the templates built into every client, so a template made from one can hold them itself.
/// The files repeat <c>src/Vora.Web/src/theme/clientTemplates</c>, and a web test fails when they differ.
/// </summary>
public static class BuiltInTemplates
{
    private const string Fallback = "vora-cinema";

    public static readonly IReadOnlySet<string> Ids = new HashSet<string>(StringComparer.Ordinal) { Fallback, "vora-aurora" };

    /// <summary>Built in once. A server where one is in use keeps it as its own template, see <see cref="RetiredTemplateKeeper"/>.</summary>
    public static readonly IReadOnlySet<string> RetiredIds = new HashSet<string>(StringComparer.Ordinal) { "vora-noir", "vora-velvet" };

    /// <summary>What <c>extends</c> may name. An older template can still start from a retired one.</summary>
    public static readonly IReadOnlySet<string> Parents = Ids.Union(RetiredIds).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Fills in what the manifest leaves out with the look it has now, takes out the <c>extends</c> link, and adds the
    /// pictures that came with it to <paramref name="files"/>. A manifest the checks will refuse is left for them.
    /// </summary>
    public static void CopyInto(JsonObject manifest, IDictionary<string, byte[]> files)
    {
        var parentId = manifest["extends"] is JsonValue link && link.TryGetValue<string>(out var text) ? text : null;
        if (manifest["extends"] != null && (parentId == null || !Parents.Contains(parentId))) return;
        if (manifest["tokens"] is not JsonObject tokens) return;

        var parent = JsonNode.Parse(TemplateFiles.ReadResource($"BuiltIn/{parentId ?? Fallback}/{TemplateFiles.Manifest}"))!.AsObject();
        foreach (var (group, values) in parent["tokens"]!.AsObject()) AddMissing(tokens, group, values!.AsObject());

        // Without a link the clients take only the tokens from the fallback, never its pictures.
        if (parentId != null)
        {
            if (parent["backgrounds"] is JsonObject backgrounds) AddMissing(manifest, "backgrounds", backgrounds);
            foreach (var picture in PicturesOf(manifest, parentId)) files.TryAdd(TemplateFiles.AssetsFolder + picture, TemplateFiles.ReadResource($"BuiltIn/{parentId}/{picture}"));
        }

        manifest.Remove("extends");
    }

    /// <summary>A retired template as files of its own.</summary>
    public static Dictionary<string, byte[]> ReadRetired(string id)
    {
        var manifest = JsonNode.Parse(TemplateFiles.ReadResource($"BuiltIn/{id}/{TemplateFiles.Manifest}"))!.AsObject();
        var files = PicturesOf(manifest, id).ToDictionary(picture => TemplateFiles.AssetsFolder + picture, picture => TemplateFiles.ReadResource($"BuiltIn/{id}/{picture}"), StringComparer.Ordinal);
        files[TemplateFiles.Manifest] = TemplateFiles.ReadResource($"BuiltIn/{id}/{TemplateFiles.Manifest}");
        return files;
    }

    internal static void AddMissing(JsonObject owner, string name, JsonObject values)
    {
        if (owner[name] == null) owner[name] = new JsonObject();
        if (owner[name] is not JsonObject own) return;
        foreach (var (key, value) in values)
        {
            if (!own.ContainsKey(key)) own[key] = value!.DeepClone();
        }
    }

    private static IEnumerable<string> PicturesOf(JsonObject manifest, string parentId)
    {
        var picture = $"{TemplatePicture.NamePrefix}{parentId}.jpg";
        return manifest["backgrounds"] is JsonObject backgrounds
            && backgrounds.Any(slot => slot.Value is JsonObject shown && shown["image"] is JsonValue image && image.TryGetValue<string>(out var name) && name == picture)
                ? [picture]
                : [];
    }
}

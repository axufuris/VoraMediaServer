using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace Vora.Application.Templates;

public interface IClientTemplateBundleLoader : IBundleSource;

public class ClientTemplateBundleLoader(IReadOnlyList<string> bundleRootPaths, ILogger<ClientTemplateBundleLoader> logger)
    : BundleLoader(bundleRootPaths, "client template", logger), IClientTemplateBundleLoader
{
    public static string? FindProblem(JsonElement manifest)
    {
        if (FindMissing(manifest) is { } missing) return missing;

        var id = TryGetString(manifest, "id")!;
        return BuiltInTemplates.Ids.Contains(id)
            ? $"id '{id}' is reserved for built-in templates"
            : TemplateManifestValidator.FindProblem(manifest, BuiltInTemplates.Parents);
    }

    protected override string? FindManifestProblem(JsonElement manifest) => FindProblem(manifest);

    protected override string Complete(string rawJson, JsonElement manifest, string bundlePath) =>
        TryGetString(manifest, "extends") is { } parent && BuiltInTemplates.RetiredIds.Contains(parent) ? CompleteFromRetired(rawJson, bundlePath) : rawJson;

    // The clients no longer hold the retired templates, so they can't fill in the rest themselves.
    private static string CompleteFromRetired(string rawJson, string bundlePath)
    {
        var manifest = JsonNode.Parse(rawJson)!.AsObject();
        var pictures = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        BuiltInTemplates.CopyInto(manifest, pictures);
        foreach (var (name, content) in pictures)
        {
            var target = Path.Combine(bundlePath, name);
            if (!File.Exists(target)) TemplateFiles.WriteWhole(target, content);
        }

        return manifest.ToJsonString();
    }
}

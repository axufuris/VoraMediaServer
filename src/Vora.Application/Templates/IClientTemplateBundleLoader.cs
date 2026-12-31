using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace Vora.Application.Templates;

public interface IClientTemplateBundleLoader
{
    IReadOnlyList<TemplateBundle> GetBundles();
    TemplateBundle? Get(string id);
    int Refresh();
}

public class ClientTemplateBundleLoader : IClientTemplateBundleLoader
{
    private readonly IReadOnlyList<string> _bundleRootPaths;
    private readonly ILogger<ClientTemplateBundleLoader> _logger;
    private readonly object _lock = new();
    private Dictionary<string, TemplateBundle> _bundles = new(StringComparer.Ordinal);

    public ClientTemplateBundleLoader(IReadOnlyList<string> bundleRootPaths, ILogger<ClientTemplateBundleLoader> logger)
    {
        _bundleRootPaths = bundleRootPaths;
        _logger = logger;
        Refresh();
    }

    public IReadOnlyList<TemplateBundle> GetBundles()
    {
        lock (_lock)
        {
            return _bundles.Values.ToList();
        }
    }

    public TemplateBundle? Get(string id)
    {
        lock (_lock)
        {
            return _bundles.GetValueOrDefault(id);
        }
    }

    public int Refresh()
    {
        var loaded = new Dictionary<string, TemplateBundle>(StringComparer.Ordinal);

        foreach (var dir in BundleFolders())
        {
            var folderName = Path.GetFileName(dir);
            if (folderName.EndsWith(".tmp", StringComparison.Ordinal)) continue;
            var manifestPath = Path.Combine(dir, "manifest.json");
            if (!File.Exists(manifestPath))
            {
                _logger.LogWarning("Skipping client template {FolderName}: missing manifest.json", folderName);
                continue;
            }

            try
            {
                var json = File.ReadAllText(manifestPath);
                var bundle = ParseAndValidate(json, dir, folderName, _logger);
                if (bundle != null)
                {
                    if (loaded.ContainsKey(bundle.Id))
                    {
                        _logger.LogWarning("Skipping client template {FolderName}: duplicate template id '{BundleId}'", folderName, bundle.Id);
                        continue;
                    }
                    loaded[bundle.Id] = bundle;
                    foreach (var warning in bundle.Warnings)
                    {
                        _logger.LogWarning("Client template '{BundleId}': {Warning}", bundle.Id, warning);
                    }
                    _logger.LogInformation("Loaded client template '{BundleId}' ({BundleName})", bundle.Id, bundle.Name);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load client template {FolderName}", folderName);
            }
        }

        lock (_lock) { _bundles = loaded; }
        return loaded.Count;
    }

    private IEnumerable<string> BundleFolders()
    {
        foreach (var root in _bundleRootPaths)
        {
            string[] folders;
            try
            {
                if (!Directory.Exists(root)) continue;
                folders = Directory.GetDirectories(root);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "Could not read the client templates folder {Folder}", root);
                continue;
            }

            foreach (var folder in folders.Order(StringComparer.Ordinal))
            {
                yield return folder;
            }
        }
    }

    public static string? FindProblem(JsonElement manifest)
    {
        if (manifest.ValueKind != JsonValueKind.Object) return "root is not an object";

        foreach (var required in (string[])["id", "name", "version"])
        {
            if (string.IsNullOrWhiteSpace(TryGetString(manifest, required))) return $"missing '{required}'";
        }

        var id = TryGetString(manifest, "id")!;
        return BuiltInTemplates.Ids.Contains(id)
            ? $"id '{id}' is reserved for built-in templates"
            : TemplateManifestValidator.FindProblem(manifest, BuiltInTemplates.Parents);
    }

    private static TemplateBundle? ParseAndValidate(string rawJson, string bundlePath, string folderName, ILogger logger)
    {
        using var doc = JsonDocument.Parse(rawJson);
        var root = doc.RootElement;

        var problem = FindProblem(root);
        if (problem != null) return Reject(folderName, problem, logger);

        var id = TryGetString(root, "id")!;
        if (!string.Equals(folderName, id, StringComparison.Ordinal))
        {
            return Reject(folderName, $"folder name '{folderName}' must match manifest id '{id}'", logger);
        }

        if (TryGetString(root, "extends") is { } parent && BuiltInTemplates.RetiredIds.Contains(parent)) rawJson = CompleteFromRetired(rawJson, bundlePath);
        var manifestJson = TemplateStyle.Clamp(rawJson);
        return new TemplateBundle
        {
            Id = id,
            Name = TryGetString(root, "name")!,
            Version = TryGetString(root, "version")!,
            Author = TryGetString(root, "author"),
            Description = TryGetString(root, "description"),
            PreviewRelativePath = TryGetString(root, "preview"),
            BundlePath = bundlePath,
            ManifestJson = manifestJson,
            ClientManifestJson = TemplatePictureAddress.AddVersions(manifestJson, bundlePath),
            Warnings = TemplateReadability.FindWarnings(root),
            Revision = TemplateRevision.Compute(rawJson, bundlePath),
        };
    }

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

    private static TemplateBundle? Reject(string folderName, string reason, ILogger logger)
    {
        logger.LogWarning("Rejected client template {FolderName}: {Reason}", folderName, reason);
        return null;
    }

    private static string? TryGetString(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

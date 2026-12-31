using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Vora.Application.Templates;

public interface IBundleSource
{
    IReadOnlyList<TemplateBundle> GetBundles();
    TemplateBundle? Get(string id);
    int Refresh();
}

/// <summary>Reads the looks kept as folders with a <c>manifest.json</c>: client templates and admin themes. The first folder with an id wins.</summary>
public abstract class BundleLoader : IBundleSource
{
    private readonly IReadOnlyList<string> _bundleRootPaths;
    private readonly ILogger _logger;
    private readonly string _kind;
    private readonly object _lock = new();
    private Dictionary<string, TemplateBundle> _bundles = new(StringComparer.Ordinal);

    protected BundleLoader(IReadOnlyList<string> bundleRootPaths, string kind, ILogger logger)
    {
        _bundleRootPaths = bundleRootPaths;
        _kind = kind;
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
                _logger.LogWarning("Skipping {Kind} {FolderName}: missing manifest.json", _kind, folderName);
                continue;
            }

            try
            {
                var json = File.ReadAllText(manifestPath);
                var bundle = ParseAndValidate(json, dir, folderName);
                if (bundle != null)
                {
                    if (loaded.ContainsKey(bundle.Id))
                    {
                        _logger.LogWarning("Skipping {Kind} {FolderName}: duplicate id '{BundleId}'", _kind, folderName, bundle.Id);
                        continue;
                    }
                    loaded[bundle.Id] = bundle;
                    foreach (var warning in bundle.Warnings)
                    {
                        _logger.LogWarning("{Kind} '{BundleId}': {Warning}", _kind, bundle.Id, warning);
                    }
                    _logger.LogInformation("Loaded {Kind} '{BundleId}' ({BundleName})", _kind, bundle.Id, bundle.Name);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load {Kind} {FolderName}", _kind, folderName);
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
                _logger.LogError(ex, "Could not read the {Kind} folder {Folder}", _kind, root);
                continue;
            }

            foreach (var folder in folders.Order(StringComparer.Ordinal))
            {
                yield return folder;
            }
        }
    }

    protected abstract string? FindManifestProblem(JsonElement manifest);

    protected virtual string Complete(string rawJson, JsonElement manifest, string bundlePath) => rawJson;

    protected static string? FindMissing(JsonElement manifest)
    {
        if (manifest.ValueKind != JsonValueKind.Object) return "root is not an object";
        return ((string[])["id", "name", "version"])
            .Where(required => string.IsNullOrWhiteSpace(TryGetString(manifest, required)))
            .Select(required => $"missing '{required}'")
            .FirstOrDefault();
    }

    private TemplateBundle? ParseAndValidate(string rawJson, string bundlePath, string folderName)
    {
        using var doc = JsonDocument.Parse(rawJson);
        var root = doc.RootElement;

        var problem = FindManifestProblem(root);
        if (problem != null) return Reject(folderName, problem);

        var id = TryGetString(root, "id")!;
        if (!string.Equals(folderName, id, StringComparison.Ordinal))
        {
            return Reject(folderName, $"folder name '{folderName}' must match manifest id '{id}'");
        }

        rawJson = Complete(rawJson, root, bundlePath);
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

    private TemplateBundle? Reject(string folderName, string reason)
    {
        _logger.LogWarning("Rejected {Kind} {FolderName}: {Reason}", _kind, folderName, reason);
        return null;
    }

    protected static string? TryGetString(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

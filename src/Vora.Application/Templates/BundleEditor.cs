using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Vora.Application.Templates;

/// <summary>
/// Creates and changes the looks kept as folders in the data folder: client templates and admin themes.
/// <typeparamref name="TItem"/> is what the admin page gets for one of them.
/// </summary>
public abstract partial class BundleEditor<TItem>(string bundlesFolder, string noun, IBundleSource bundles) where TItem : class
{
    private const int LongestName = 60;
    private const int LongestDescription = 300;

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true };

    protected IBundleSource Bundles { get; } = bundles;

    private readonly string _folder = Path.GetFullPath(bundlesFolder);

    public abstract TItem? Get(string id);

    protected abstract bool IsTaken(string id);
    protected abstract string? FindProblem(JsonElement manifest);
    /// <summary>Writes in what the manifest takes from a built-in one, with the pictures that come with it.</summary>
    protected abstract void FillIn(JsonObject manifest, IDictionary<string, byte[]> files);
    protected abstract Task NotifyAsync();
    protected virtual void BeforeAdding(string id) { }

    public TemplateCheckVM Check(JsonObject manifest)
    {
        var tested = (JsonObject)manifest.DeepClone();
        tested["id"] = "check";
        using var document = JsonDocument.Parse(tested.ToJsonString());
        var problem = FindProblem(document.RootElement);
        return new TemplateCheckVM(problem, problem == null ? TemplateReadability.FindWarnings(document.RootElement) : []);
    }

    public Task<TItem> CreateAsync(JsonObject manifest) => ChangeAsync(() =>
    {
        var id = FreeId(NameOf(manifest));
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        PrepareInto(files, manifest, id);
        return Add(id, files);
    });

    public Task<TItem?> UpdateAsync(string id, JsonObject manifest, string? revision) => ChangeAsync<TItem?>(() =>
    {
        if (Own(id) is not { } bundle) return null;
        if (revision != null && revision != bundle.Revision) throw new TemplateChangedException(noun);

        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        PrepareInto(files, manifest, id);
        // The manifest goes last, so it never names a picture that isn't there yet.
        foreach (var (name, content) in files.OrderBy(file => file.Key == TemplateFiles.Manifest)) TemplateFiles.WriteWhole(Path.Combine(bundle.BundlePath, name), content);
        RemoveUnusedUploads(bundle.BundlePath, Encoding.UTF8.GetString(files[TemplateFiles.Manifest]));
        return Reload(id);
    });

    public Task<TItem?> CopyAsync(string id, string name) => ChangeAsync<TItem?>(() =>
    {
        if (Bundles.Get(id) is not { } bundle) return null;

        var files = TemplateFiles.Read(bundle.BundlePath);
        var manifest = JsonNode.Parse(bundle.ManifestJson)!.AsObject();
        manifest["name"] = name;
        var copyId = FreeId(NameOf(manifest));
        PrepareInto(files, manifest, copyId);
        return Add(copyId, files);
    });

    public Task<string?> AddPictureAsync(string id, byte[] upload)
    {
        var (content, extension) = TemplatePicture.Prepare(upload);
        return ChangeAsync<string?>(() =>
        {
            if (Own(id) is not { } bundle) return null;
            var name = $"{TemplatePicture.NamePrefix}{Guid.NewGuid():N}{extension}";
            TemplateFiles.WriteWhole(Path.Combine(bundle.BundlePath, "assets", name), content);
            Bundles.Refresh();
            return name;
        }, notify: false);
    }

    /// <summary>Complete on its own, also for one placed by hand that names a built-in one.</summary>
    public byte[]? Export(string id)
    {
        if (Bundles.Get(id) is not { } bundle) return null;
        var files = TemplateFiles.Read(bundle.BundlePath);
        PrepareInto(files, JsonNode.Parse(bundle.ManifestJson)!.AsObject(), id);
        return TemplateFiles.Zip(files);
    }

    public Task<TItem> ImportAsync(Stream zip)
    {
        var files = TemplateFiles.Unzip(zip, noun);
        JsonObject manifest;
        try
        {
            manifest = JsonNode.Parse(files[TemplateFiles.Manifest]) as JsonObject
                ?? throw new TemplateEditException($"That {noun}'s manifest.json isn't valid.");
        }
        catch (JsonException)
        {
            throw new TemplateEditException($"That {noun}'s manifest.json isn't valid.");
        }

        return ChangeAsync(() =>
        {
            var given = manifest["id"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
            var id = FreeId(given ?? NameOf(manifest));
            PrepareInto(files, manifest, id);
            return Add(id, files);
        });
    }

    protected IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>> ReadOwn() => Bundles.GetBundles()
        .Where(IsOwn)
        .ToDictionary(bundle => bundle.Id, bundle => (IReadOnlyDictionary<string, byte[]>)TemplateFiles.Read(bundle.BundlePath), StringComparer.Ordinal);

    protected Task RestoreOwnAsync(IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>> saved, Action<string>? restored = null) => ChangeAsync(() =>
    {
        foreach (var (id, files) in saved)
        {
            if (!TemplateManifestValidator.IsValidId(id) || !files.ContainsKey(TemplateFiles.Manifest) || !files.Keys.All(TemplateFiles.IsSafeName)) continue;
            TemplateFiles.Write(FolderOf(id), files);
            restored?.Invoke(id);
        }

        return Bundles.Refresh();
    });

    protected Task<bool> DeleteOwnAsync(string id, Action? deleted = null) => ChangeAsync(() =>
    {
        if (Own(id) is not { } bundle) return false;
        Directory.Delete(bundle.BundlePath, recursive: true);
        deleted?.Invoke();
        Bundles.Refresh();
        return true;
    }, notify: false);

    /// <summary>True when a folder was added, changed or removed by hand since the last read.</summary>
    protected Task<bool> RefreshAsync() => ChangeAsync(() =>
    {
        var before = Revisions();
        Bundles.Refresh();
        return !before.SetEquals(Revisions());
    }, notify: false);

    private HashSet<(string Id, string Revision)> Revisions() => Bundles.GetBundles().Select(bundle => (bundle.Id, bundle.Revision)).ToHashSet();

    protected TItem WriteNew(string id, IReadOnlyDictionary<string, byte[]> files)
    {
        TemplateFiles.Write(FolderOf(id), files);
        return Reload(id);
    }

    private TItem Add(string id, IReadOnlyDictionary<string, byte[]> files)
    {
        BeforeAdding(id);
        return WriteNew(id, files);
    }

    private TItem Reload(string id)
    {
        Bundles.Refresh();
        return Get(id) ?? throw new TemplateEditException($"The {noun} was saved but could not be read back. Check the server log.");
    }

    protected async Task<T> ChangeAsync<T>(Func<T> change, bool notify = true)
    {
        T result;
        await Gate.WaitAsync();
        try
        {
            result = change();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new TemplateEditException($"Vora could not write to its {noun}s folder: {ex.Message}");
        }
        finally
        {
            Gate.Release();
        }

        if (notify && result is not null) await NotifyAsync();
        return result;
    }

    protected void PrepareInto(Dictionary<string, byte[]> files, JsonObject manifest, string id)
    {
        var saved = (JsonObject)manifest.DeepClone();
        saved.Remove("assetsBaseUrl");
        FillIn(saved, files);
        saved["id"] = id;
        saved["name"] = NameOf(manifest);
        if (saved["version"] is not JsonValue version || !version.TryGetValue<string>(out var text) || string.IsNullOrWhiteSpace(text)) saved["version"] = "1.0.0";
        if (saved["description"] is JsonValue about && about.TryGetValue<string>(out var description) && description.Length > LongestDescription)
        {
            throw new TemplateEditException($"The description can be at most {LongestDescription} characters.");
        }

        var json = saved.ToJsonString(Readable);
        using (var document = JsonDocument.Parse(json))
        {
            if (FindProblem(document.RootElement) is { } problem) throw new TemplateEditException($"The {noun} can't be saved: {problem}.");
        }

        var content = Encoding.UTF8.GetBytes(TemplateStyle.Clamp(json));
        files[TemplateFiles.Manifest] = content.Length > TemplateFiles.MaxManifestBytes ? throw new TemplateEditException($"The {noun} is too large.") : content;
    }

    private string NameOf(JsonObject manifest)
    {
        var name = manifest["name"] is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim() : "";
        if (name.Length == 0) throw new TemplateEditException($"Give the {noun} a name.");
        return name.Length > LongestName ? throw new TemplateEditException($"The name can be at most {LongestName} characters.") : name;
    }

    private string FreeId(string wanted)
    {
        var start = NotInAnId().Replace(wanted.ToLowerInvariant(), "-").Trim('-', '.', '_');
        if (start.Length > 48) start = start[..48].TrimEnd('-', '.', '_');
        if (start.Length == 0) start = noun;

        var id = start;
        for (var number = 2; IsTaken(id) || Directory.Exists(FolderOf(id)); number++) id = $"{start}-{number}";
        return id;
    }

    private static void RemoveUnusedUploads(string bundlePath, string manifestJson)
    {
        var assets = Path.Combine(bundlePath, "assets");
        if (!Directory.Exists(assets)) return;
        foreach (var file in Directory.EnumerateFiles(assets).Where(file => TemplatePicture.IsUnused(Path.GetFileName(file), manifestJson))) File.Delete(file);
    }

    private TemplateBundle? Own(string id) => Bundles.Get(id) is { } bundle && IsOwn(bundle) ? bundle : null;

    protected bool IsOwn(TemplateBundle bundle) => Path.GetFullPath(bundle.BundlePath) == FolderOf(bundle.Id);

    private string FolderOf(string id) => Path.Combine(_folder, id);

    [GeneratedRegex("[^a-z0-9._-]+")]
    private static partial Regex NotInAnId();
}

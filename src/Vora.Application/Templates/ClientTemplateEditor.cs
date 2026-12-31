using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Vora.Application.Analysis;
using Vora.Application.Settings;

namespace Vora.Application.Templates;

public interface IClientTemplateEditor
{
    /// <summary>Reads the folders again first, so a template copied into one is found and sent to the clients.</summary>
    Task<IReadOnlyList<AdminTemplateVM>> GetAllAsync();
    AdminTemplateVM? Get(string id);
    TemplateCheckVM Check(JsonObject manifest);
    Task<AdminTemplateVM> CreateAsync(JsonObject manifest);
    Task<AdminTemplateVM?> UpdateAsync(string id, JsonObject manifest, string? revision);
    Task<AdminTemplateVM?> CopyAsync(string id, string name);
    Task<bool> DeleteAsync(string id);
    Task<AdminTemplateVM?> SetSharingAsync(string id, TemplateSharing sharing);
    Task<string?> AddPictureAsync(string id, byte[] upload);
    byte[]? Export(string id);
    Task<AdminTemplateVM> ImportAsync(Stream zip);
    IReadOnlyList<HolidayTemplateVM> GetHolidays();
    Task<AdminTemplateVM?> AddHolidayAsync(string id);

    /// <summary>Makes a template that was built in one of the server's own, once. One the admin deleted stays deleted.</summary>
    Task KeepRetiredAsync(string id);

    IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>> ReadOwnTemplates();
    Task RestoreAsync(IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>> templates, IReadOnlyDictionary<string, TemplateSharing> sharing);
}

/// <summary>Creates and changes the custom templates in the data folder. A new one is shared with nobody until the admin says so.</summary>
public sealed partial class ClientTemplateEditor(
    string templatesFolder,
    IClientTemplateBundleLoader bundles,
    IClientTemplateRegistry registry,
    ITemplateSharingStore sharingStore,
    ISystemSettingsRepository settingsRepository,
    IClientNotifier notifier) : IClientTemplateEditor
{
    private const string FallbackTemplateId = "vora-cinema";
    private const int LongestName = 60;
    private const int LongestDescription = 300;

    // Addresses beside /api/admin/templates/{id}, which would hide a template with the same id.
    private static readonly HashSet<string> TakenIds = ["check", "default", "holidays", "import", "rescan", "schedules"];

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true };

    private readonly string _folder = Path.GetFullPath(templatesFolder);

    public async Task<IReadOnlyList<AdminTemplateVM>> GetAllAsync()
    {
        var changed = await ChangeAsync(() =>
        {
            var before = Revisions();
            bundles.Refresh();
            return !before.SetEquals(Revisions());
        }, notify: false);

        if (changed) await notifier.NotifyClientTemplateConfigurationChangedAsync();
        return registry.GetAll().Select(Describe).ToList();
    }

    private HashSet<(string Id, string Revision)> Revisions() => bundles.GetBundles().Select(bundle => (bundle.Id, bundle.Revision)).ToHashSet();

    public AdminTemplateVM? Get(string id) => bundles.Get(id) != null && registry.Get(id) is { } meta ? Describe(meta) : null;

    private AdminTemplateVM Describe(TemplateMetaVM meta)
    {
        var bundle = bundles.Get(meta.Id);
        return new AdminTemplateVM
        {
            Template = meta,
            CanEdit = bundle != null && IsOwn(bundle),
            Sharing = meta.IsBuiltIn ? TemplateSharing.WithEveryone : sharingStore.Get(meta.Id),
            Warnings = bundle?.Warnings ?? [],
            Manifest = bundle == null ? null : JsonNode.Parse(bundle.ManifestJson)!.AsObject(),
        };
    }

    public TemplateCheckVM Check(JsonObject manifest)
    {
        var tested = (JsonObject)manifest.DeepClone();
        tested["id"] = "check";
        using var document = JsonDocument.Parse(tested.ToJsonString());
        var problem = ClientTemplateBundleLoader.FindProblem(document.RootElement);
        return new TemplateCheckVM(problem, problem == null ? TemplateReadability.FindWarnings(document.RootElement) : []);
    }

    public Task<AdminTemplateVM> CreateAsync(JsonObject manifest) => ChangeAsync(() =>
    {
        var id = FreeId(NameOf(manifest));
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        PrepareInto(files, manifest, id);
        return Add(id, files);
    });

    public Task<AdminTemplateVM?> UpdateAsync(string id, JsonObject manifest, string? revision) => ChangeAsync<AdminTemplateVM?>(() =>
    {
        if (Own(id) is not { } bundle) return null;
        if (revision != null && revision != bundle.Revision) throw new TemplateChangedException();

        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        PrepareInto(files, manifest, id);
        // The manifest goes last, so it never names a picture that isn't there yet.
        foreach (var (name, content) in files.OrderBy(file => file.Key == TemplateFiles.Manifest)) TemplateFiles.WriteWhole(Path.Combine(bundle.BundlePath, name), content);
        RemoveUnusedUploads(bundle.BundlePath, Encoding.UTF8.GetString(files[TemplateFiles.Manifest]));
        return Reload(id);
    });

    public Task<AdminTemplateVM?> CopyAsync(string id, string name) => ChangeAsync<AdminTemplateVM?>(() =>
    {
        if (bundles.Get(id) is not { } bundle) return null;

        var files = TemplateFiles.Read(bundle.BundlePath);
        var manifest = JsonNode.Parse(bundle.ManifestJson)!.AsObject();
        manifest["name"] = name;
        var copyId = FreeId(NameOf(manifest));
        PrepareInto(files, manifest, copyId);
        return Add(copyId, files);
    });

    public async Task<bool> DeleteAsync(string id)
    {
        var deleted = await ChangeAsync(() =>
        {
            if (Own(id) is not { } bundle) return false;
            Directory.Delete(bundle.BundlePath, recursive: true);
            // What is left tells KeepRetiredAsync that this one was deleted.
            if (BuiltInTemplates.RetiredIds.Contains(id)) sharingStore.Set(id, TemplateSharing.WithNobody);
            else sharingStore.Remove(id);
            bundles.Refresh();
            return true;
        }, notify: false);
        if (!deleted) return false;

        var settings = await settingsRepository.GetSettingsForUpdateAsync();
        if (settings.DefaultClientTemplateId == id && !registry.Exists(id))
        {
            settings.DefaultClientTemplateId = FallbackTemplateId;
            await settingsRepository.SaveChangesAsync();
        }

        await notifier.NotifyClientTemplateConfigurationChangedAsync();
        return true;
    }

    public async Task<AdminTemplateVM?> SetSharingAsync(string id, TemplateSharing sharing)
    {
        if (!sharing.Everyone && bundles.Get(id) != null && (await settingsRepository.GetSettingsAsync()).DefaultClientTemplateId == id)
        {
            throw new TemplateEditException("This is the server default, so it stays shared with everyone. Set another template as the default first.");
        }

        return await ChangeAsync(() => SaveSharing(id, sharing));
    }

    private AdminTemplateVM? SaveSharing(string id, TemplateSharing sharing)
    {
        if (bundles.Get(id) == null) return null;
        sharingStore.Set(id, new TemplateSharing
        {
            Everyone = sharing.Everyone,
            AccountIds = (sharing.AccountIds ?? []).Distinct().ToList(),
            ProfileIds = (sharing.ProfileIds ?? []).Distinct().ToList(),
        });
        return Get(id);
    }

    public Task<string?> AddPictureAsync(string id, byte[] upload)
    {
        var (content, extension) = TemplatePicture.Prepare(upload);
        return ChangeAsync<string?>(() =>
        {
            if (Own(id) is not { } bundle) return null;
            var name = $"{TemplatePicture.NamePrefix}{Guid.NewGuid():N}{extension}";
            TemplateFiles.WriteWhole(Path.Combine(bundle.BundlePath, "assets", name), content);
            bundles.Refresh();
            return name;
        }, notify: false);
    }

    /// <summary>Complete on its own, also for a template placed by hand that names a built-in one.</summary>
    public byte[]? Export(string id)
    {
        if (bundles.Get(id) is not { } bundle) return null;
        var files = TemplateFiles.Read(bundle.BundlePath);
        PrepareInto(files, JsonNode.Parse(bundle.ManifestJson)!.AsObject(), id);
        return TemplateFiles.Zip(files);
    }

    public Task<AdminTemplateVM> ImportAsync(Stream zip)
    {
        var files = TemplateFiles.Unzip(zip);
        JsonObject manifest;
        try
        {
            manifest = JsonNode.Parse(files[TemplateFiles.Manifest]) as JsonObject
                ?? throw new TemplateEditException("That template's manifest.json isn't valid.");
        }
        catch (JsonException)
        {
            throw new TemplateEditException("That template's manifest.json isn't valid.");
        }

        return ChangeAsync(() =>
        {
            var given = manifest["id"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
            var id = FreeId(given ?? NameOf(manifest));
            PrepareInto(files, manifest, id);
            return Add(id, files);
        });
    }

    public IReadOnlyList<HolidayTemplateVM> GetHolidays() => HolidayTemplates.Ids.Select(id =>
    {
        var manifest = JsonNode.Parse(HolidayTemplates.Read(id)[TemplateFiles.Manifest])!;
        return new HolidayTemplateVM
        {
            Id = id,
            Name = manifest["name"]!.GetValue<string>(),
            Description = manifest["description"]!.GetValue<string>(),
            Thumbnail = HolidayTemplates.Thumbnail(id),
            Added = registry.Exists(id),
        };
    }).ToList();

    /// <summary>Adds a holiday template as one of the server's own, for everyone. One already there keeps the admin's changes and sharing.</summary>
    public Task<AdminTemplateVM?> AddHolidayAsync(string id) => ChangeAsync<AdminTemplateVM?>(() =>
    {
        if (!HolidayTemplates.Ids.Contains(id)) return null;
        if (Get(id) is { } existing) return existing;

        var files = HolidayTemplates.Read(id);
        PrepareInto(files, JsonNode.Parse(files[TemplateFiles.Manifest])!.AsObject(), id);
        TemplateFiles.Write(FolderOf(id), files);
        sharingStore.Set(id, TemplateSharing.WithEveryone);
        return Reload(id);
    });

    public Task KeepRetiredAsync(string id) => ChangeAsync<AdminTemplateVM?>(() =>
    {
        if (!BuiltInTemplates.RetiredIds.Contains(id) || sharingStore.Has(id) || registry.Exists(id)) return null;
        TemplateFiles.Write(FolderOf(id), BuiltInTemplates.ReadRetired(id));
        sharingStore.Set(id, TemplateSharing.WithEveryone);
        return Reload(id);
    });

    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>> ReadOwnTemplates() => bundles.GetBundles()
        .Where(IsOwn)
        .ToDictionary(bundle => bundle.Id, bundle => (IReadOnlyDictionary<string, byte[]>)TemplateFiles.Read(bundle.BundlePath), StringComparer.Ordinal);

    public Task RestoreAsync(IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>> templates, IReadOnlyDictionary<string, TemplateSharing> sharing) => ChangeAsync(() =>
    {
        foreach (var (id, files) in templates)
        {
            if (!TemplateManifestValidator.IsValidId(id) || !files.ContainsKey(TemplateFiles.Manifest) || !files.Keys.All(TemplateFiles.IsSafeName)) continue;
            TemplateFiles.Write(FolderOf(id), files);
            sharingStore.Set(id, sharing.GetValueOrDefault(id) ?? TemplateSharing.WithNobody);
        }

        return bundles.Refresh();
    });

    private AdminTemplateVM Add(string id, IReadOnlyDictionary<string, byte[]> files)
    {
        sharingStore.Set(id, TemplateSharing.WithNobody);
        TemplateFiles.Write(FolderOf(id), files);
        return Reload(id);
    }

    private AdminTemplateVM Reload(string id)
    {
        bundles.Refresh();
        return Get(id) ?? throw new TemplateEditException("The template was saved but could not be read back. Check the server log.");
    }

    private async Task<T> ChangeAsync<T>(Func<T> change, bool notify = true)
    {
        T result;
        await Gate.WaitAsync();
        try
        {
            result = change();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new TemplateEditException($"Vora could not write to its templates folder: {ex.Message}");
        }
        finally
        {
            Gate.Release();
        }

        if (notify && result is not null) await notifier.NotifyClientTemplateConfigurationChangedAsync();
        return result;
    }

    private static void PrepareInto(Dictionary<string, byte[]> files, JsonObject manifest, string id)
    {
        var saved = (JsonObject)manifest.DeepClone();
        saved.Remove("assetsBaseUrl");
        BuiltInTemplates.CopyInto(saved, files);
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
            if (ClientTemplateBundleLoader.FindProblem(document.RootElement) is { } problem) throw new TemplateEditException($"The template can't be saved: {problem}.");
        }

        var content = Encoding.UTF8.GetBytes(TemplateStyle.Clamp(json));
        files[TemplateFiles.Manifest] = content.Length > TemplateFiles.MaxManifestBytes ? throw new TemplateEditException("The template is too large.") : content;
    }

    private static string NameOf(JsonObject manifest)
    {
        var name = manifest["name"] is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim() : "";
        if (name.Length == 0) throw new TemplateEditException("Give the template a name.");
        return name.Length > LongestName ? throw new TemplateEditException($"The name can be at most {LongestName} characters.") : name;
    }

    private string FreeId(string wanted)
    {
        var start = NotInAnId().Replace(wanted.ToLowerInvariant(), "-").Trim('-', '.', '_');
        if (start.Length > 48) start = start[..48].TrimEnd('-', '.', '_');
        if (start.Length == 0) start = "template";

        var id = start;
        for (var number = 2; TakenIds.Contains(id) || BuiltInTemplates.RetiredIds.Contains(id) || registry.Exists(id) || Directory.Exists(FolderOf(id)); number++) id = $"{start}-{number}";
        return id;
    }

    private static void RemoveUnusedUploads(string bundlePath, string manifestJson)
    {
        var assets = Path.Combine(bundlePath, "assets");
        if (!Directory.Exists(assets)) return;
        foreach (var file in Directory.EnumerateFiles(assets).Where(file => TemplatePicture.IsUnused(Path.GetFileName(file), manifestJson))) File.Delete(file);
    }

    private TemplateBundle? Own(string id) => bundles.Get(id) is { } bundle && IsOwn(bundle) ? bundle : null;

    private bool IsOwn(TemplateBundle bundle) => Path.GetFullPath(bundle.BundlePath) == FolderOf(bundle.Id);

    private string FolderOf(string id) => Path.Combine(_folder, id);

    [GeneratedRegex("[^a-z0-9._-]+")]
    private static partial Regex NotInAnId();
}

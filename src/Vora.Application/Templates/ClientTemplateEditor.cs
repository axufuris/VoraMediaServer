using System.Text.Json;
using System.Text.Json.Nodes;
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
public sealed class ClientTemplateEditor(
    string templatesFolder,
    IClientTemplateBundleLoader bundles,
    IClientTemplateRegistry registry,
    ITemplateSharingStore sharingStore,
    ISystemSettingsRepository settingsRepository,
    IClientNotifier notifier) : BundleEditor<AdminTemplateVM>(templatesFolder, "template", bundles), IClientTemplateEditor
{
    private const string FallbackTemplateId = "vora-cinema";

    // Addresses beside /api/admin/templates/{id}, which would hide a template with the same id.
    private static readonly HashSet<string> TakenIds = ["check", "default", "holidays", "import", "rescan", "schedules"];

    public async Task<IReadOnlyList<AdminTemplateVM>> GetAllAsync()
    {
        if (await RefreshAsync()) await NotifyAsync();
        return registry.GetAll().Select(Describe).ToList();
    }

    public override AdminTemplateVM? Get(string id) => Bundles.Get(id) != null && registry.Get(id) is { } meta ? Describe(meta) : null;

    private AdminTemplateVM Describe(TemplateMetaVM meta)
    {
        var bundle = Bundles.Get(meta.Id);
        return new AdminTemplateVM
        {
            Template = meta,
            CanEdit = bundle != null && IsOwn(bundle),
            Sharing = meta.IsBuiltIn ? TemplateSharing.WithEveryone : sharingStore.Get(meta.Id),
            Warnings = bundle?.Warnings ?? [],
            Manifest = bundle == null ? null : JsonNode.Parse(bundle.ManifestJson)!.AsObject(),
        };
    }

    protected override bool IsTaken(string id) => TakenIds.Contains(id) || BuiltInTemplates.RetiredIds.Contains(id) || registry.Exists(id);

    protected override string? FindProblem(JsonElement manifest) => ClientTemplateBundleLoader.FindProblem(manifest);

    protected override void FillIn(JsonObject manifest, IDictionary<string, byte[]> files) => BuiltInTemplates.CopyInto(manifest, files);

    protected override Task NotifyAsync() => notifier.NotifyClientTemplateConfigurationChangedAsync();

    protected override void BeforeAdding(string id) => sharingStore.Set(id, TemplateSharing.WithNobody);

    public async Task<bool> DeleteAsync(string id)
    {
        var deleted = await DeleteOwnAsync(id, () =>
        {
            // What is left tells KeepRetiredAsync that this one was deleted.
            if (BuiltInTemplates.RetiredIds.Contains(id)) sharingStore.Set(id, TemplateSharing.WithNobody);
            else sharingStore.Remove(id);
        });
        if (!deleted) return false;

        var settings = await settingsRepository.GetSettingsForUpdateAsync();
        if (settings.DefaultClientTemplateId == id && !registry.Exists(id))
        {
            settings.DefaultClientTemplateId = FallbackTemplateId;
            await settingsRepository.SaveChangesAsync();
        }

        await NotifyAsync();
        return true;
    }

    public async Task<AdminTemplateVM?> SetSharingAsync(string id, TemplateSharing sharing)
    {
        if (!sharing.Everyone && Bundles.Get(id) != null && (await settingsRepository.GetSettingsAsync()).DefaultClientTemplateId == id)
        {
            throw new TemplateEditException("This is the server default, so it stays shared with everyone. Set another template as the default first.");
        }

        return await ChangeAsync(() => SaveSharing(id, sharing));
    }

    private AdminTemplateVM? SaveSharing(string id, TemplateSharing sharing)
    {
        if (Bundles.Get(id) == null) return null;
        sharingStore.Set(id, new TemplateSharing
        {
            Everyone = sharing.Everyone,
            AccountIds = (sharing.AccountIds ?? []).Distinct().ToList(),
            ProfileIds = (sharing.ProfileIds ?? []).Distinct().ToList(),
        });
        return Get(id);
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
        WriteNew(id, files);
        sharingStore.Set(id, TemplateSharing.WithEveryone);
        return Get(id);
    });

    public Task KeepRetiredAsync(string id) => ChangeAsync<AdminTemplateVM?>(() =>
    {
        if (!BuiltInTemplates.RetiredIds.Contains(id) || sharingStore.Has(id) || registry.Exists(id)) return null;
        WriteNew(id, BuiltInTemplates.ReadRetired(id));
        sharingStore.Set(id, TemplateSharing.WithEveryone);
        return Get(id);
    });

    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>> ReadOwnTemplates() => ReadOwn();

    public Task RestoreAsync(IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>> templates, IReadOnlyDictionary<string, TemplateSharing> sharing) =>
        RestoreOwnAsync(templates, id => sharingStore.Set(id, sharing.GetValueOrDefault(id) ?? TemplateSharing.WithNobody));
}

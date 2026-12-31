using System.Text.Json;
using System.Text.Json.Nodes;
using Vora.Application.Analysis;
using Vora.Application.Settings;
using Vora.Application.Templates;

namespace Vora.Application.Themes;

public interface IThemeEditor
{
    /// <summary>Reads the folders again first, so a theme copied into one is found.</summary>
    Task<IReadOnlyList<AdminThemeVM>> GetAllAsync();
    AdminThemeVM? Get(string id);
    TemplateCheckVM Check(JsonObject manifest);
    Task<AdminThemeVM> CreateAsync(JsonObject manifest);
    Task<AdminThemeVM?> UpdateAsync(string id, JsonObject manifest, string? revision);
    Task<AdminThemeVM?> CopyAsync(string id, string name);
    Task<bool> DeleteAsync(string id);
    Task<string?> AddPictureAsync(string id, byte[] upload);
    byte[]? Export(string id);
    Task<AdminThemeVM> ImportAsync(Stream zip);
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>> ReadOwnThemes();
    Task RestoreAsync(IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>> themes);
}

/// <summary>Creates and changes the custom admin themes in the data folder.</summary>
public sealed class ThemeEditor(
    string themesFolder,
    IThemeBundleLoader bundles,
    IThemeRegistry registry,
    ISystemSettingsRepository settingsRepository,
    IClientNotifier notifier) : BundleEditor<AdminThemeVM>(themesFolder, "theme", bundles), IThemeEditor
{
    // Addresses beside /api/admin/themes/{id}, which would hide a theme with the same id.
    private static readonly HashSet<string> TakenIds = ["active", "check", "import"];

    public async Task<IReadOnlyList<AdminThemeVM>> GetAllAsync()
    {
        if (await RefreshAsync()) await NotifyAsync();
        return registry.GetAll().Select(Describe).ToList();
    }

    public override AdminThemeVM? Get(string id) => Bundles.Get(id) != null && registry.Get(id) is { } meta ? Describe(meta) : null;

    public async Task<bool> DeleteAsync(string id)
    {
        if (!await DeleteOwnAsync(id)) return false;

        var settings = await settingsRepository.GetSettingsForUpdateAsync();
        if (settings.AdminThemeId == id)
        {
            if (!registry.Exists(id))
            {
                settings.AdminThemeId = BuiltInThemes.Fallback;
                await settingsRepository.SaveChangesAsync();
            }

            await notifier.NotifyAdminThemeChangedAsync(settings.AdminThemeId);
        }

        return true;
    }

    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>> ReadOwnThemes() => ReadOwn();

    public Task RestoreAsync(IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>> themes) => RestoreOwnAsync(themes);

    protected override bool IsTaken(string id) => TakenIds.Contains(id) || registry.Exists(id);

    protected override string? FindProblem(JsonElement manifest) => ThemeBundleLoader.FindProblem(manifest);

    protected override void FillIn(JsonObject manifest, IDictionary<string, byte[]> files) => BuiltInThemes.CopyInto(manifest);

    protected override async Task NotifyAsync() =>
        await notifier.NotifyAdminThemeChangedAsync((await settingsRepository.GetSettingsAsync()).AdminThemeId);

    private AdminThemeVM Describe(ThemeMetaVM meta)
    {
        var bundle = Bundles.Get(meta.Id);
        return new AdminThemeVM
        {
            Theme = meta,
            CanEdit = bundle != null && IsOwn(bundle),
            Warnings = bundle?.Warnings ?? [],
            Manifest = bundle == null ? null : JsonNode.Parse(bundle.ManifestJson)!.AsObject(),
        };
    }
}

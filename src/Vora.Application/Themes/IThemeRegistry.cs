using Vora.Application.Templates;

namespace Vora.Application.Themes;

public interface IThemeRegistry
{
    /// <summary>The built-in themes first, then the server's own by name.</summary>
    IReadOnlyList<ThemeMetaVM> GetAll();
    ThemeMetaVM? Get(string id);
    bool Exists(string id);
    /// <summary>Null for a built-in theme, which the web app carries itself.</summary>
    string? GetManifestJson(string id);
}

public class ThemeRegistry(IThemeBundleLoader bundles) : IThemeRegistry
{
    private static readonly IReadOnlyList<ThemeMetaVM> BuiltIn =
    [
        ToBuiltIn("vora-dark", "Vora Dark", "Cool zinc neutrals with a brighter amber accent."),
        ToBuiltIn("vora-light", "Vora Light", "Warm neutrals with an amber accent. Editorial and quiet."),
        ToBuiltIn("vora-ocean", "Vora Ocean", "Deep navy surfaces with a teal accent. Cooler, more technical."),
    ];

    public IReadOnlyList<ThemeMetaVM> GetAll() =>
        [.. BuiltIn, .. bundles.GetBundles().Select(ToMeta).OrderBy(meta => meta.Name, StringComparer.OrdinalIgnoreCase)];

    public ThemeMetaVM? Get(string id) =>
        BuiltIn.FirstOrDefault(theme => theme.Id == id) ?? (bundles.Get(id) is { } bundle ? ToMeta(bundle) : null);

    public bool Exists(string id) => Get(id) is not null;

    public string? GetManifestJson(string id) => bundles.Get(id)?.ClientManifestJson;

    private static ThemeMetaVM ToBuiltIn(string id, string name, string description) => new()
    {
        Id = id,
        Name = name,
        Version = "1.0.0",
        Author = "Vora",
        Description = description,
        IsBuiltIn = true,
    };

    private static ThemeMetaVM ToMeta(TemplateBundle bundle) => new()
    {
        Id = bundle.Id,
        Name = bundle.Name,
        Version = bundle.Version,
        Author = bundle.Author,
        Description = bundle.Description,
        Preview = bundle.PreviewRelativePath is null ? null : $"/api/admin/themes/{bundle.Id}/assets/{bundle.PreviewRelativePath}",
        Revision = bundle.Revision,
    };
}

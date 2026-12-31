using Vora.Application.Templates;

namespace Vora.Application.Themes;

public interface IThemeAssetService
{
    string? ResolveAssetPath(string themeId, string assetPath);
}

public class ThemeAssetService(IThemeBundleLoader bundles) : IThemeAssetService
{
    public string? ResolveAssetPath(string themeId, string assetPath) =>
        !string.IsNullOrWhiteSpace(themeId) && !string.IsNullOrWhiteSpace(assetPath) && bundles.Get(themeId) is { } bundle
            ? BundleAssets.Resolve(bundle, assetPath)
            : null;
}

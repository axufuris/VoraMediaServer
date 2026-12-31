namespace Vora.Application.Templates;

public static class BundleAssets
{
    /// <summary>The file in the bundle's assets folder, or null when it isn't there or the path leads out of that folder.</summary>
    public static string? Resolve(TemplateBundle bundle, string assetPath)
    {
        var trimmed = TemplatePictureAddress.WithoutVersion(assetPath.TrimStart('/', '\\'));

        var assetsRoot = Path.GetFullPath(Path.Combine(bundle.BundlePath, "assets"));
        var combined = Path.GetFullPath(Path.Combine(assetsRoot, trimmed));

        var assetsRootWithSep = assetsRoot.EndsWith(Path.DirectorySeparatorChar)
            ? assetsRoot
            : assetsRoot + Path.DirectorySeparatorChar;

        if (!combined.StartsWith(assetsRootWithSep, StringComparison.Ordinal))
        {
            return null;
        }

        if (!File.Exists(combined)) return null;

        return combined;
    }
}

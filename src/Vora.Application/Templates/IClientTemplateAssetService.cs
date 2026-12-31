namespace Vora.Application.Templates;

public interface IClientTemplateAssetService
{
    string? ResolveAssetPath(string templateId, string assetPath);
}

public class ClientTemplateAssetService(IClientTemplateBundleLoader bundles) : IClientTemplateAssetService
{
    public string? ResolveAssetPath(string templateId, string assetPath) =>
        !string.IsNullOrWhiteSpace(templateId) && !string.IsNullOrWhiteSpace(assetPath) && bundles.Get(templateId) is { } bundle
            ? BundleAssets.Resolve(bundle, assetPath)
            : null;
}

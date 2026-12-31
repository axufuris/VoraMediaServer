using System.Text.Json;
using Microsoft.Extensions.Logging;
using Vora.Application.Templates;

namespace Vora.Application.Themes;

public interface IThemeBundleLoader : IBundleSource;

public class ThemeBundleLoader(IReadOnlyList<string> bundleRootPaths, ILogger<ThemeBundleLoader> logger)
    : BundleLoader(bundleRootPaths, "admin theme", logger), IThemeBundleLoader
{
    public static string? FindProblem(JsonElement manifest)
    {
        if (FindMissing(manifest) is { } missing) return missing;

        var id = TryGetString(manifest, "id")!;
        return BuiltInThemes.Ids.Contains(id)
            ? $"id '{id}' is reserved for built-in themes"
            : TemplateManifestValidator.FindProblem(manifest, BuiltInThemes.Ids, "theme");
    }

    protected override string? FindManifestProblem(JsonElement manifest) => FindProblem(manifest);
}

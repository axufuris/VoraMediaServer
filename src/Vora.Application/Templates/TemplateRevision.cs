using System.Security.Cryptography;
using System.Text;

namespace Vora.Application.Templates;

public static class TemplateRevision
{
    private const int Length = 16;

    public static string Compute(string manifestJson, string bundlePath)
    {
        var content = new StringBuilder(manifestJson);
        var assets = new DirectoryInfo(Path.Combine(bundlePath, "assets"));
        if (assets.Exists)
        {
            foreach (var file in assets.EnumerateFiles("*", SearchOption.AllDirectories)
                .Where(f => !TemplatePicture.IsUnused(f.Name, manifestJson))
                .OrderBy(f => f.FullName, StringComparer.Ordinal))
            {
                content.Append('\n').Append(Path.GetRelativePath(assets.FullName, file.FullName).Replace('\\', '/'))
                    .Append('|').Append(file.Length)
                    .Append('|').Append(file.LastWriteTimeUtc.Ticks);
            }
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(content.ToString()));
        return Convert.ToHexStringLower(hash)[..Length];
    }
}

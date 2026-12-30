using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Vora.Application.Templates;

/// <summary>
/// The version in a picture's address: <c>v-0123456789ab/snow.jpg</c> for the file <c>snow.jpg</c>. It changes
/// with the file, so an app can keep a picture for good and still show the new one after it is replaced.
/// </summary>
public static partial class TemplatePictureAddress
{
    private const int Length = 12;

    /// <summary>The manifest the apps get, with a version on every picture that is a file of the template.</summary>
    public static string AddVersions(string manifestJson, string bundlePath)
    {
        if (JsonNode.Parse(manifestJson) is not JsonObject manifest || manifest["backgrounds"] is not JsonObject backgrounds) return manifestJson;

        var assets = Path.Combine(bundlePath, "assets");
        foreach (var (_, slot) in backgrounds)
        {
            if (slot is not JsonObject picture || picture["image"] is not JsonValue value || !value.TryGetValue<string>(out var name)) continue;
            name = name.Trim();
            if (name.Contains(':')) continue;
            var file = new FileInfo(Path.Combine(assets, name));
            if (file.Exists) picture["image"] = $"v-{VersionOf(file)}/{name}";
        }

        return manifest.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    public static string VersionOf(FileInfo file)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{file.Length}|{file.LastWriteTimeUtc.Ticks}"));
        return Convert.ToHexStringLower(hash)[..Length];
    }

    public static bool HasVersion(string assetPath) => Version().IsMatch(assetPath);

    public static string WithoutVersion(string assetPath) => Version().Replace(assetPath, "");

    [GeneratedRegex("^v-[0-9a-f]{12}/")]
    private static partial Regex Version();
}

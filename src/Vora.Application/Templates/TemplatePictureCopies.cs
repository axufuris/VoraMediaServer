using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp;

namespace Vora.Application.Templates;

public interface ITemplatePictureCopies
{
    /// <summary>The file to send for a template's picture: the picture itself, or a smaller copy when it is too heavy for the apps.</summary>
    Task<string> GetAsync(string templateId, string picturePath);
}

/// <summary>
/// Keeps smaller copies of the pictures that came with an imported template or were put in its folder by hand.
/// A copy is made when an app first asks for the picture. The template's own file is never changed.
/// </summary>
public class TemplatePictureCopies(string folder, IClientTemplateBundleLoader bundles, ILogger<TemplatePictureCopies> logger) : ITemplatePictureCopies
{
    private const long HeaviestBytes = 3 * 1024 * 1024;
    private static readonly HashSet<string> PictureExtensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };

    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<string> GetAsync(string templateId, string picturePath)
    {
        if (!PictureExtensions.Contains(Path.GetExtension(picturePath))) return picturePath;

        try
        {
            var file = new FileInfo(picturePath);
            var home = Path.Combine(folder, templateId);
            var name = NameOf(picturePath);
            var pattern = $"{name}-{TemplatePictureAddress.VersionOf(file)}.*";
            if (Find(home, pattern) is { } ready) return ready;
            if (!IsTooHeavy(file)) return picturePath;

            await _gate.WaitAsync();
            try
            {
                if (Find(home, pattern) is { } made) return made;
                var (content, extension) = TemplatePicture.Prepare(await File.ReadAllBytesAsync(picturePath));
                RemoveOld(home, name);
                var copy = Path.Combine(home, Path.ChangeExtension(pattern, extension));
                TemplateFiles.WriteWhole(copy, content);
                return copy;
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception ex) when (ex is TemplateEditException or ImageFormatException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not make a smaller copy of a picture of client template '{TemplateId}'", templateId);
            return picturePath;
        }
    }

    private static bool IsTooHeavy(FileInfo file)
    {
        var info = Image.Identify(file.FullName);
        return info.FrameMetadataCollection.Count <= 1
            && (file.Length > HeaviestBytes || Math.Max(info.Width, info.Height) > TemplatePicture.LongestSide);
    }

    private static string? Find(string home, string pattern) =>
        Directory.Exists(home) ? Directory.EnumerateFiles(home, pattern).FirstOrDefault(path => !path.EndsWith(".tmp", StringComparison.Ordinal)) : null;

    private static string NameOf(string path) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..12];

    private void RemoveOld(string home, string name)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var other in Directory.GetDirectories(folder).Where(other => bundles.Get(Path.GetFileName(other)) == null))
        {
            Directory.Delete(other, recursive: true);
        }

        if (!Directory.Exists(home)) return;
        foreach (var old in Directory.GetFiles(home, $"{name}-*")) File.Delete(old);
    }
}

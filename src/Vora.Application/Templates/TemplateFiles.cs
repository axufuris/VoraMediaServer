using System.IO.Compression;
using System.Text.RegularExpressions;
using Vora.Application.FileSystem;

namespace Vora.Application.Templates;

/// <summary>A template as a set of files: <c>manifest.json</c> and the pictures in <c>assets/</c>.</summary>
public static partial class TemplateFiles
{
    public const string Manifest = "manifest.json";
    public const string AssetsFolder = "assets/";
    public const int MaxManifestBytes = 1024 * 1024;
    public const int MaxPictureBytes = 10 * 1024 * 1024;

    private const int MaxFiles = 60;
    private const long MaxTotalBytes = 100L * 1024 * 1024;

    public static Dictionary<string, byte[]> Read(string bundlePath)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [Manifest] = File.ReadAllBytes(Path.Combine(bundlePath, Manifest)),
        };

        var assets = Path.Combine(bundlePath, "assets");
        if (!Directory.Exists(assets)) return files;

        foreach (var file in Directory.EnumerateFiles(assets, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            files[AssetsFolder + Path.GetRelativePath(assets, file).Replace('\\', '/')] = File.ReadAllBytes(file);
        }

        return files;
    }

    /// <summary>Writes beside the folder first, so a failed write never leaves half a template.</summary>
    public static void Write(string bundlePath, IReadOnlyDictionary<string, byte[]> files)
    {
        var building = $"{bundlePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            foreach (var (name, content) in files)
            {
                var target = Path.Combine(building, name.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, content);
            }

            if (Directory.Exists(bundlePath)) Directory.Delete(bundlePath, recursive: true);
            Directory.Move(building, bundlePath);
        }
        finally
        {
            if (Directory.Exists(building)) Directory.Delete(building, recursive: true);
        }
    }

    /// <summary>A template file that is part of this build.</summary>
    public static byte[] ReadResource(string name)
    {
        using var file = typeof(TemplateFiles).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The template file {name} is missing from this build.");
        using var buffer = new MemoryStream();
        file.CopyTo(buffer);
        return buffer.ToArray();
    }

    public static void WriteWhole(string path, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var building = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(building, content);
            File.Move(building, path, overwrite: true);
        }
        finally
        {
            File.Delete(building);
        }
    }

    public static byte[] Zip(IReadOnlyDictionary<string, byte[]> files)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in files)
            {
                using var entry = archive.CreateEntry(name, CompressionLevel.Optimal).Open();
                entry.Write(content);
            }
        }

        return buffer.ToArray();
    }

    /// <summary>Reads an exported template. The files may sit in one folder, as they do when a person zips the folder itself.</summary>
    public static Dictionary<string, byte[]> Unzip(Stream zip, string noun)
    {
        ZipArchive archive;
        try
        {
            archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IOException)
        {
            throw new TemplateEditException("That file isn't a zip file.");
        }

        using (archive)
        {
            var manifests = archive.Entries.Where(entry => entry.Name == Manifest && entry.FullName.Count(c => c == '/') <= 1).ToList();
            if (manifests.Count != 1) throw new TemplateEditException($"That zip file doesn't hold a Vora {noun}.");
            var folder = manifests[0].FullName[..^Manifest.Length];

            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            long total = 0;
            foreach (var entry in archive.Entries.Where(entry => entry.Name.Length > 0 && entry.FullName.StartsWith(folder, StringComparison.Ordinal)))
            {
                var name = entry.FullName[folder.Length..];
                if (name != Manifest && !name.StartsWith(AssetsFolder, StringComparison.Ordinal)) continue;

                byte[] content;
                try
                {
                    content = ReadEntry(entry, name == Manifest ? MaxManifestBytes : MaxPictureBytes);
                }
                catch (InvalidDataException)
                {
                    throw new TemplateEditException("That zip file is damaged.");
                }

                total += content.Length;
                if (files.Count >= MaxFiles || total > MaxTotalBytes) throw new TemplateEditException($"That {noun} holds too many files.");
                if (name != Manifest) CheckPicture(name, content);
                if (!files.TryAdd(name, content)) throw new TemplateEditException("That zip file holds the same file twice.");
            }

            return files;
        }
    }

    public static bool IsSafeName(string name) => name == Manifest || (AssetPattern().IsMatch(name) && !name.Contains("..", StringComparison.Ordinal));

    public static void CheckPicture(string name, byte[] content)
    {
        if (!IsSafeName(name)) throw new TemplateEditException($"'{name}' has a name Vora can't use. Use letters, numbers, dots, dashes and underscores.");

        var type = ImageContentValidator.DetectImageExtension(content);
        var extension = Path.GetExtension(name).ToLowerInvariant();
        if (type == null || (extension == ".jpeg" ? ".jpg" : extension) != type)
        {
            throw new TemplateEditException($"'{name}' isn't a JPEG, PNG or WebP picture.");
        }
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry, int limit)
    {
        using var source = entry.Open();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = source.Read(chunk)) > 0)
        {
            if (buffer.Length + read > limit) throw new TemplateEditException($"'{entry.Name}' is larger than {limit / 1024 / 1024} MB.");
            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    [GeneratedRegex(@"^assets/([A-Za-z0-9_-][A-Za-z0-9._-]*/)*[A-Za-z0-9_-][A-Za-z0-9._-]*\z")]
    private static partial Regex AssetPattern();
}

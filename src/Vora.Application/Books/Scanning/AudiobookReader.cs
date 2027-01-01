using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vora.Application.Settings;
using Vora.Plugins;

namespace Vora.Application.Books.Scanning;

public interface IAudiobookReader
{
    Task<AudiobookScanRecord?> ReadAsync(Guid libraryId, AudiobookUnit unit, bool standsAlone, string? customPattern, CancellationToken cancellationToken = default);
}

public sealed class AudiobookReader(
    IAudiobookTagReader tagReader,
    IAudiobookProbe probe,
    IOptions<StoragePathsOptions> storagePaths,
    ILogger<AudiobookReader> logger) : IAudiobookReader
{
    private const string CustomArtworkUrlPrefix = "/api/artwork/custom/";
    private const long LargestSidecarBytes = 1024 * 1024;

    private readonly string _artworkFolder = StorageRoots.CustomArtwork(storagePaths.Value);

    public async Task<AudiobookScanRecord?> ReadAsync(Guid libraryId, AudiobookUnit unit, bool standsAlone, string? customPattern, CancellationToken cancellationToken = default)
    {
        var files = new List<AudiobookFile>();
        foreach (var path in unit.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await probe.ReadAsync(path, cancellationToken) is not { DurationSeconds: > 0 } facts)
            {
                logger.LogWarning("Left {FilePath} out of its audiobook: no playable audio could be read from it.", path);
                continue;
            }
            files.Add(new AudiobookFile(path, LinkedFiles.SizeOnDisk(path) ?? 0, facts, tagReader.Read(path)));
        }
        if (files.Count == 0) return null;

        var ordered = AudiobookTimeline.InOrder(unit.Root, files);
        var tags = ordered[0].Tags;
        var identity = AudiobookIdentities.Resolve(unit, AudiobookPathNames.Read(unit, standsAlone, customPattern), tags);
        var ownsFolder = !standsAlone && !string.Equals(unit.Folder, unit.Root, StringComparison.Ordinal);

        return new AudiobookScanRecord(
            libraryId,
            unit.Folder,
            identity,
            ordered,
            AudiobookTimeline.Chapters(ordered, identity.Title, await CueChaptersAsync(ordered, cancellationToken)),
            tags.Description ?? (ownsFolder ? await SidecarAsync(Path.Combine(unit.Folder, "desc.txt"), cancellationToken) : null),
            tags.Publisher,
            tags.Language,
            SaveCover(ordered));
    }

    private static async Task<IReadOnlyList<AudioChapter>?> CueChaptersAsync(IReadOnlyList<AudiobookFile> files, CancellationToken cancellationToken)
    {
        if (files.Count != 1) return null;
        var cue = await SidecarAsync(Path.ChangeExtension(files[0].Path, ".cue"), cancellationToken);
        return cue == null ? null : CueSheet.Parse(cue, files[0].Facts.DurationSeconds);
    }

    private static async Task<string?> SidecarAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > LargestSidecarBytes) return null;
            var text = (await File.ReadAllTextAsync(path, cancellationToken)).Trim();
            return text.Length == 0 ? null : text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private string? SaveCover(IReadOnlyList<AudiobookFile> files)
    {
        var tags = files.Select(f => f.Tags).FirstOrDefault(t => t.Cover is { Length: > 0 });
        if (tags?.Cover is not { } bytes) return null;

        try
        {
            var name = $"book_cover_{Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()[..24]}{ExtensionFor(tags.CoverMimeType)}";
            var path = Path.Combine(_artworkFolder, name);
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(_artworkFolder);
                var partial = $"{path}.{Guid.NewGuid():N}.tmp";
                File.WriteAllBytes(partial, bytes);
                File.Move(partial, path, overwrite: true);
            }
            return CustomArtworkUrlPrefix + name;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not save the cover inside {FilePath}.", files[0].Path);
            return null;
        }
    }

    private static string ExtensionFor(string? mimeType) => mimeType switch
    {
        "image/png" => ".png",
        "image/webp" => ".webp",
        "image/gif" => ".gif",
        _ => ".jpg"
    };
}

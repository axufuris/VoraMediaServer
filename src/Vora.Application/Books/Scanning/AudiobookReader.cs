using Microsoft.Extensions.Logging;
using Vora.Plugins;

namespace Vora.Application.Books.Scanning;

public interface IAudiobookReader
{
    Task<AudiobookScanRecord?> ReadAsync(Guid libraryId, AudiobookUnit unit, bool standsAlone, string? customPattern, CancellationToken cancellationToken = default);
    IReadOnlyList<string> ReadGenres(string filePath);
}

public sealed class AudiobookReader(
    IAudiobookTagReader tagReader,
    IAudiobookProbe probe,
    IBookCoverStore covers,
    ILogger<AudiobookReader> logger) : IAudiobookReader
{
    private const long LargestSidecarBytes = 1024 * 1024;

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

        return new AudiobookScanRecord
        {
            LibraryId = libraryId,
            FolderPath = unit.Folder,
            Identity = identity,
            Files = ordered,
            Chapters = AudiobookTimeline.Chapters(ordered, identity.Title, await CueChaptersAsync(ordered, cancellationToken)),
            Overview = BookText.Plain(tags.Description) ?? (ownsFolder ? await SidecarAsync(Path.Combine(unit.Folder, "desc.txt"), cancellationToken) : null),
            Publisher = tags.Publisher,
            Language = tags.Language,
            Genres = FileGenres.Clean(tags.Genres),
            CoverUrl = SaveCover(ordered) ?? (ownsFolder ? covers.SaveFromFolder(unit.Folder) : null)
        };
    }

    public IReadOnlyList<string> ReadGenres(string filePath) => FileGenres.Clean(tagReader.Read(filePath).Genres);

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
        return tags?.Cover is { } picture ? covers.Save(picture, ExtensionFor(tags.CoverMimeType), files[0].Path) : null;
    }

    private static string ExtensionFor(string? mimeType) => mimeType switch
    {
        "image/png" => ".png",
        "image/webp" => ".webp",
        "image/gif" => ".gif",
        _ => ".jpg"
    };
}

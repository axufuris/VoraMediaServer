using Microsoft.Extensions.Logging;
using Vora.Application.Media;
using Vora.Application.Media.Dtos;
using Vora.Domain.Enums;
using Vora.Plugins;

namespace Vora.Application.Libraries;

public interface IChangedFileCheck
{
    Task<List<ChangedFile>> FindAsync(Guid libraryId, LibraryType type, CancellationToken cancellationToken = default);
}

public sealed record ChangedFile(string FilePath, long SizeBytes);

public sealed class ChangedFileCheck : IChangedFileCheck
{
    private readonly IMediaRepository _mediaRepository;
    private readonly ILogger<ChangedFileCheck> _logger;

    public ChangedFileCheck(IMediaRepository mediaRepository, ILogger<ChangedFileCheck> logger)
    {
        _mediaRepository = mediaRepository;
        _logger = logger;
    }

    internal enum FileState { Unchanged, Changed, SizeFromLink }

    public async Task<List<ChangedFile>> FindAsync(Guid libraryId, LibraryType type, CancellationToken cancellationToken = default)
    {
        var music = type == LibraryType.Music;
        var parts = await _mediaRepository.GetLibraryPartFileStatesAsync(libraryId);
        var changed = new List<ChangedFile>();
        var sizes = new Dictionary<Guid, long>();

        foreach (var folder in parts.GroupBy(p => Path.GetDirectoryName(p.FilePath) ?? string.Empty, StringComparer.Ordinal).Where(g => g.Key.Length > 0))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var files = ListFolder(folder.Key);
            if (files == null) continue;

            foreach (var part in folder)
            {
                if (!files.TryGetValue(Path.GetFileName(part.FilePath), out var file)) continue;
                var (state, size) = Compare(part, file, music);
                if (state == FileState.Changed) changed.Add(new ChangedFile(part.FilePath, size));
                else if (state == FileState.SizeFromLink) sizes[part.PartId] = size;
            }
        }

        if (sizes.Count > 0)
        {
            await _mediaRepository.SetPartFileSizesAsync(sizes);
            _logger.LogInformation("Stored the real size of {Count} linked file(s) in library {LibraryId}.", sizes.Count, libraryId);
        }
        return changed;
    }

    internal static (FileState State, long Size) Compare(PartFileStateDto part, FileInfo file, bool music)
    {
        if (LinkedFiles.SizeOnDisk(file) is not long size || size == part.FileSizeBytes) return (FileState.Unchanged, 0);
        if (!music) return (part.LastAnalyzedAt == null ? FileState.Unchanged : FileState.Changed, size);
        if (part.FileSizeBytes == null || (file.LinkTarget != null && part.FileSizeBytes == file.Length)) return (FileState.SizeFromLink, size);
        return (FileState.Changed, size);
    }

    private Dictionary<string, FileInfo>? ListFolder(string folder)
    {
        try
        {
            var directory = new DirectoryInfo(folder);
            if (!directory.Exists) return null;
            return directory.EnumerateFiles().ToDictionary(f => f.Name, StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not list {Folder} while checking for changed files.", folder);
            return null;
        }
    }
}

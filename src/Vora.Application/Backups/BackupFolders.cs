using System.Text.Json;
using Vora.Application.Backups.ViewModels;
using Vora.Application.Settings;
using Vora.Domain.Enums;

namespace Vora.Application.Backups;

public sealed record LibraryFoldersHere(string Name, LibraryType Type, IReadOnlyList<string> Folders);

public static class BackupFolders
{
    public const string ServerSettingsKey = "settings.server";

    private static readonly char[] Separators = { '/', '\\' };

    public static async Task<List<BackupFolderVM>> ReadAsync(
        IBackupReader reader,
        IReadOnlyList<LibraryFoldersHere> librariesHere,
        Func<string, bool> existsHere,
        CancellationToken ct)
    {
        var folders = new List<BackupFolderVM>();
        var libraries = await reader.ReadJsonAsync<List<LibraryRow>>($"{BackupManager.LibraryDefinitionsKey}/libraries.json", ct) ?? new List<LibraryRow>();
        foreach (var library in libraries)
        {
            var here = librariesHere.FirstOrDefault(l => l.Type == library.Type && string.Equals(l.Name, library.Name, StringComparison.OrdinalIgnoreCase));
            var paths = (library.FolderPaths ?? new List<string>()).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
            foreach (var path in paths)
            {
                Add(folders, path, $"Library {library.Name}", here == null ? null : Pair(path, paths.Count, here.Folders));
            }
        }

        var settings = (await reader.ReadJsonAsync<List<SettingsRow>>($"{ServerSettingsKey}/rows.json", ct))?.FirstOrDefault();
        if (settings != null)
        {
            if (!string.IsNullOrWhiteSpace(settings.DvrStoragePath)) Add(folders, settings.DvrStoragePath, "DVR recordings", null);
            if (!string.IsNullOrWhiteSpace(settings.TranscoderTempDirectory) && settings.TranscoderTempDirectory != TranscodeFolder.LinuxDefault)
            {
                Add(folders, settings.TranscoderTempDirectory, "Transcode folder", null);
            }
            if (BackupsFolderIn(settings.BackupConfigurationJson) is { } backups) Add(folders, backups, "Backups folder", null);
        }

        foreach (var folder in folders)
        {
            folder.ExistsHere = existsHere(folder.Path);
            if (folder.ExistsHere) folder.Suggested = null;
        }
        return folders;
    }

    public static string? BackupsFolderIn(string? backupConfigurationJson)
    {
        if (string.IsNullOrWhiteSpace(backupConfigurationJson)) return null;
        try
        {
            var folder = JsonSerializer.Deserialize<BackupSettings>(backupConfigurationJson)?.OverrideDirectory;
            return string.IsNullOrWhiteSpace(folder) ? null : folder;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string? MapBackupsFolder(string? backupConfigurationJson, BackupPathMap paths)
    {
        if (paths.IsEmpty || string.IsNullOrWhiteSpace(backupConfigurationJson)) return backupConfigurationJson;
        try
        {
            var settings = JsonSerializer.Deserialize<BackupSettings>(backupConfigurationJson);
            if (settings == null || string.IsNullOrWhiteSpace(settings.OverrideDirectory)) return backupConfigurationJson;
            var mapped = paths.Map(settings.OverrideDirectory);
            if (mapped == settings.OverrideDirectory) return backupConfigurationJson;
            settings.OverrideDirectory = mapped;
            return JsonSerializer.Serialize(settings);
        }
        catch (JsonException)
        {
            return backupConfigurationJson;
        }
    }

    private static void Add(List<BackupFolderVM> folders, string path, string usedBy, string? suggested)
    {
        var known = folders.FirstOrDefault(f => f.Path == path);
        if (known == null)
        {
            folders.Add(new BackupFolderVM { Path = path, UsedBy = new List<string> { usedBy }, Suggested = suggested });
            return;
        }
        if (!known.UsedBy.Contains(usedBy)) known.UsedBy.Add(usedBy);
        known.Suggested ??= suggested;
    }

    private static string? Pair(string backupFolder, int backupFolderCount, IReadOnlyList<string> foldersHere)
    {
        var name = LastName(backupFolder);
        var sameName = foldersHere.Where(f => string.Equals(LastName(f), name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (sameName.Count == 1) return sameName[0];
        return backupFolderCount == 1 && foldersHere.Count == 1 ? foldersHere[0] : null;
    }

    private static string LastName(string path) =>
        path.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? string.Empty;

    private sealed class LibraryRow
    {
        public string Name { get; set; } = string.Empty;
        public LibraryType Type { get; set; }
        public List<string>? FolderPaths { get; set; }
    }

    private sealed class SettingsRow
    {
        public string? DvrStoragePath { get; set; }
        public string? TranscoderTempDirectory { get; set; }
        public string? BackupConfigurationJson { get; set; }
    }
}

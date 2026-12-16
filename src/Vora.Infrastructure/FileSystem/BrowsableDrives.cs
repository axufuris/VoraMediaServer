using Vora.Application.FileSystem.ViewModels;

namespace Vora.Infrastructure.FileSystem;

internal sealed record DriveFacts(string Name, DriveType Type, bool IsReady, string? VolumeLabel);

internal static class BrowsableDrives
{
    public static List<FileSystemRootVM> From(IEnumerable<DriveFacts> drives) => drives
        .Where(drive => drive.IsReady && drive.Type is DriveType.Fixed or DriveType.Network or DriveType.Removable)
        .Select(drive => new FileSystemRootVM { Label = LabelFor(drive), Path = drive.Name })
        .OrderBy(root => root.Path, StringComparer.OrdinalIgnoreCase)
        .ToList();

    public static List<FileSystemRootVM> OnThisMachine() => From(DriveInfo.GetDrives().Select(Facts));

    private static string LabelFor(DriveFacts drive)
    {
        var letter = drive.Name.TrimEnd('\\', '/');
        var name = string.IsNullOrWhiteSpace(drive.VolumeLabel)
            ? drive.Type switch
            {
                DriveType.Network => "Network Drive",
                DriveType.Removable => "Removable Disk",
                _ => "Local Disk"
            }
            : drive.VolumeLabel.Trim();
        return $"{name} ({letter})";
    }

    private static DriveFacts Facts(DriveInfo drive)
    {
        var ready = SafeRead(() => drive.IsReady, false);
        return new DriveFacts(drive.Name, drive.DriveType, ready, ready ? SafeRead<string?>(() => drive.VolumeLabel, null) : null);
    }

    private static T SafeRead<T>(Func<T> read, T fallback)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return fallback;
        }
    }
}

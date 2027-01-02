using Microsoft.Extensions.Options;
using Vora.Application.Settings;

namespace Vora.Application.Downloads.Copies;

public interface IOfflineCopyFiles
{
    string Folder { get; }
    string PathOf(Guid copyId);
    string PartialPathOf(Guid copyId);
    long? FreeBytes();
}

public sealed class OfflineCopyFiles(IOptions<StoragePathsOptions> paths) : IOfflineCopyFiles
{
    public const string Extension = ".mp4";
    public const string PartialExtension = ".part";

    public string Folder => StorageRoots.OfflineCopies(paths.Value);

    public string PathOf(Guid copyId) => Path.Combine(Folder, $"{copyId:N}{Extension}");

    public string PartialPathOf(Guid copyId) => Path.Combine(Folder, $"{copyId:N}{PartialExtension}");

    public long? FreeBytes()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            return new DriveInfo(Path.GetFullPath(Folder)).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}

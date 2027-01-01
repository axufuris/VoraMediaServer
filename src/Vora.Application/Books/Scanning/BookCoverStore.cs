using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vora.Application.Books.Files;
using Vora.Application.Settings;

namespace Vora.Application.Books.Scanning;

public interface IBookCoverStore
{
    string? Save(byte[] picture, string extension, string bookPath);
    string? SaveFromFolder(string folder);
}

public sealed class BookCoverStore(IOptions<StoragePathsOptions> storagePaths, ILogger<BookCoverStore> logger) : IBookCoverStore
{
    public const string FileNamePrefix = "book_cover_";

    private const string CustomArtworkUrlPrefix = "/api/artwork/custom/";
    private const long LargestFolderCoverBytes = 32 * 1024 * 1024;

    private static readonly string[] FolderCoverNames = ["cover.jpg", "cover.jpeg", "cover.png", "cover.webp", "folder.jpg", "folder.jpeg", "folder.png"];

    private readonly string _artworkFolder = StorageRoots.CustomArtwork(storagePaths.Value);

    public string? Save(byte[] picture, string extension, string bookPath)
    {
        try
        {
            var name = $"{FileNamePrefix}{Convert.ToHexStringLower(SHA256.HashData(picture))[..24]}{extension}";
            var path = Path.Combine(_artworkFolder, name);
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(_artworkFolder);
                Publish(picture, path);
            }
            return CustomArtworkUrlPrefix + name;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not save the cover of {FilePath}.", bookPath);
            return null;
        }
    }

    private static void Publish(byte[] picture, string path)
    {
        var partial = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(partial, picture);
            File.Move(partial, path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && File.Exists(path))
        {
            File.Delete(partial);
        }
    }

    public string? SaveFromFolder(string folder)
    {
        try
        {
            var file = FolderCoverNames.Select(name => new FileInfo(Path.Combine(folder, name))).FirstOrDefault(info => info is { Exists: true, Length: > 0 and <= LargestFolderCoverBytes });
            if (file == null) return null;
            var picture = BookImage.Read(File.ReadAllBytes(file.FullName));
            return picture == null ? null : Save(picture.Content, picture.Extension, file.FullName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BookFileException)
        {
            return null;
        }
    }
}

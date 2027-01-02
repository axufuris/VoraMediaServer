using Vora.Application.Books.Files;
using Vora.Application.Books.Scanning;
using Vora.Application.Comics.Names;
using Vora.Application.Media;
using Vora.Plugins;

namespace Vora.Application.Comics.Scanning;

public sealed record ComicReading(ComicScanRecord? Record, string? WhyNot);

public interface IComicFileReader
{
    Task<ComicReading> ReadAsync(Guid libraryId, string root, string path, ComicVolumesOnDisk volumes, string? customPattern, bool withCover = true, CancellationToken cancellationToken = default);
    Task<string?> ReadCoverAsync(string path, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>?> ReadGenresAsync(string path, CancellationToken cancellationToken = default);
}

public sealed class ComicFileReader(IComicReader comics, IBookCoverStore covers) : IComicFileReader
{
    private const int CoverWidth = 800;

    public async Task<ComicReading> ReadAsync(Guid libraryId, string root, string path, ComicVolumesOnDisk volumes, string? customPattern, bool withCover = true, CancellationToken cancellationToken = default)
    {
        ComicBook comic;
        try
        {
            comic = await comics.ReadAsync(path, cancellationToken);
        }
        catch (BookFileException ex)
        {
            return new ComicReading(null, ex.Message);
        }

        var inside = ComicPageNames.Read(comic.PageNames);
        return new ComicReading(new ComicScanRecord
        {
            LibraryId = libraryId,
            Identity = ComicIdentities.Resolve(Path.GetRelativePath(root, path), comic.Info, inside, volumes, customPattern),
            FilePath = path,
            SizeBytes = LinkedFiles.SizeOnDisk(path) ?? 0,
            Container = ContainerOf(comic.Format),
            PageCount = comic.PageCount,
            CoverUrl = withCover ? await ReadCoverAsync(path, cancellationToken) : null,
            Info = comic.Info,
            Inside = inside
        }, null);
    }

    public async Task<IReadOnlyList<string>?> ReadGenresAsync(string path, CancellationToken cancellationToken = default)
    {
        try
        {
            return FileGenres.Clean((await comics.ReadAsync(path, cancellationToken)).Info?.Genres ?? []);
        }
        catch (BookFileException)
        {
            return [];
        }
    }

    public async Task<string?> ReadCoverAsync(string path, CancellationToken cancellationToken = default)
    {
        try
        {
            using var cover = await comics.GetCoverAsync(path, CoverWidth, cancellationToken: cancellationToken);
            using var content = new MemoryStream();
            await cover.Content.CopyToAsync(content, cancellationToken);
            return covers.Save(content.ToArray(), ExtensionOf(cover.MediaType), path);
        }
        catch (BookFileException)
        {
            return null;
        }
    }

    private static string ContainerOf(BookFileFormat format) => format switch
    {
        BookFileFormat.ComicZip => "cbz",
        BookFileFormat.ComicRar => "cbr",
        BookFileFormat.ComicSevenZip => "cb7",
        BookFileFormat.ComicTar => "cbt",
        _ => format.ToString().ToLowerInvariant()
    };

    private static string ExtensionOf(string mediaType) => mediaType switch
    {
        "image/png" => ".png",
        "image/gif" => ".gif",
        "image/webp" => ".webp",
        "image/avif" => ".avif",
        "image/jxl" => ".jxl",
        _ => ".jpg"
    };
}

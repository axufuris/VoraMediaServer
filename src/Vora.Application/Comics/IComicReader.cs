namespace Vora.Application.Comics;

public interface IComicReader
{
    Task<ComicBook> ReadAsync(string path, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ComicPage>> GetPagesAsync(string path, CancellationToken cancellationToken = default);
    Task<ComicPageImage?> GetPageAsync(string path, int index, int? width = null, bool jpegOnly = false, CancellationToken cancellationToken = default);
    Task<ComicPageImage> GetCoverAsync(string path, int? width = null, bool jpegOnly = false, CancellationToken cancellationToken = default);
}

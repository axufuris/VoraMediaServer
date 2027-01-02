using Microsoft.Extensions.Logging;
using Vora.Application.Comics.Pdf;

namespace Vora.Application.Comics.Text;

internal sealed class ComicTextPictures : IDisposable
{
    public const string FolderName = "comic-pages";
    private const long MaxBytes = 4L * 1024 * 1024 * 1024;

    private readonly string _folder;
    private readonly ComicPageCache _cache;
    private readonly ILogger<ComicPageCache> _logger;

    public ComicTextPictures(string folder, IPdfPages pdf, IAvifDecoder avif, ILogger<ComicPageCache> logger)
    {
        _folder = folder;
        _logger = logger;
        Empty();
        _cache = new ComicPageCache(folder, MaxBytes, logger);
        Reader = new ComicReader(_cache, pdf, avif);
    }

    public IComicReader Reader { get; }

    public void Forget(string comicPath) => Try(() => _cache.Remove(comicPath));

    public void Dispose() => Empty();

    private void Empty() => Try(() =>
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    });

    private void Try(Action remove)
    {
        try
        {
            remove();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not remove comic pages kept for a moment in {Folder}.", _folder);
        }
    }
}

using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp;
using Vora.Application.Books.Files;
using Vora.Domain.Entities.Comics;

namespace Vora.Application.Comics.Panels;

public interface IComicPanels
{
    Task<IReadOnlyList<ComicPanel>> FindAsync(string path, int page, CancellationToken cancellationToken = default);
}

public sealed class ComicPanels(IComicReader reader, IComicPanelFinder finder, ComicPageCache cache, ILogger<ComicPanels> logger) : IComicPanels
{
    private const string Note = "panels-1";
    private const int PictureWidth = 1200;
    private const int AtOnce = 2;
    private readonly SemaphoreSlim _places = new(AtOnce);

    public async Task<IReadOnlyList<ComicPanel>> FindAsync(string path, int page, CancellationToken cancellationToken = default)
    {
        var stamp = ComicFileStamp.Of(path);
        if (Kept(stamp, page) is { } kept) return kept;

        await _places.WaitAsync(cancellationToken);
        try
        {
            if (Kept(stamp, page) is { } justFound) return justFound;

            var started = Stopwatch.GetTimestamp();
            var panels = await FindOnPageAsync(path, page, cancellationToken);
            logger.LogDebug("Found {PanelCount} panels on page {Page} of {FilePath} in {ElapsedMs:0} ms.", panels.Count, page + 1, path, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            cache.AddNote(stamp, page, Note, JsonSerializer.SerializeToUtf8Bytes(panels));
            return panels;
        }
        finally
        {
            _places.Release();
        }
    }

    private async Task<IReadOnlyList<ComicPanel>> FindOnPageAsync(string path, int page, CancellationToken cancellationToken)
    {
        try
        {
            using var picture = await reader.GetPageAsync(path, page, PictureWidth, jpegOnly: true, cancellationToken: cancellationToken);
            return picture == null ? [] : await Task.Run(() => finder.Find(picture.Content), cancellationToken);
        }
        catch (Exception ex) when (ex is ImageFormatException or BookFileException { Problem: BookFileProblem.Unsupported })
        {
            logger.LogDebug("Page {Page} of {FilePath} is shown whole: {Reason}", page + 1, path, ex.Message);
            return [];
        }
    }

    private List<ComicPanel>? Kept(ComicFileStamp stamp, int page)
    {
        using var note = cache.OpenNote(stamp, page, Note);
        if (note == null) return null;
        try
        {
            return JsonSerializer.Deserialize<List<ComicPanel>>(note);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

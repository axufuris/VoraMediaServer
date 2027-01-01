using Microsoft.Extensions.Logging;
using Vora.Application.Books.Files;
using Vora.Application.Logging;
using Vora.Application.Media;
using Vora.Domain.Entities.Comics;

namespace Vora.Application.Comics.Panels;

public enum ComicPageEditOutcome
{
    Saved,
    NotFound,
    BadPanels
}

public interface IComicPageEditRepository
{
    Task<List<ComicPageEdit>> ListAsync(Guid issueId, CancellationToken cancellationToken = default);
    Task SavePanelsAsync(Guid issueId, ComicPage page, List<ComicPanel>? panels, CancellationToken cancellationToken = default);
    Task SaveCreditsAsync(Guid issueId, ComicPage page, bool? isCredits, CancellationToken cancellationToken = default);
}

public interface IComicPageEditor
{
    Task<ComicPageEditOutcome> SavePanelsAsync(Guid issueId, Guid versionId, int index, List<ComicPanel>? panels, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ComicPageEditOutcome> SaveCreditsAsync(Guid issueId, Guid versionId, int index, bool isCredits, MediaAccessFilter access, CancellationToken cancellationToken = default);
}

public sealed class ComicPageEditor(IComicRepository comics, IComicPageEditRepository edits, IComicReader reader, ILogger<ComicPageEditor> logger) : IComicPageEditor
{
    public const int MostPanels = 60;
    public const double SmallestSide = 0.01;
    private const double Slack = 0.0001;

    public Task<ComicPageEditOutcome> SavePanelsAsync(
        Guid issueId, Guid versionId, int index, List<ComicPanel>? panels, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        panels != null && (panels.Count > MostPanels || !panels.TrueForAll(IsOnThePage))
            ? Task.FromResult(ComicPageEditOutcome.BadPanels)
            : ChangeAsync(issueId, versionId, index, (page, _) => edits.SavePanelsAsync(issueId, page, panels, cancellationToken), access, cancellationToken);

    public Task<ComicPageEditOutcome> SaveCreditsAsync(
        Guid issueId, Guid versionId, int index, bool isCredits, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        ChangeAsync(
            issueId, versionId, index,
            (page, pages) => edits.SaveCreditsAsync(issueId, page, ComicCreditsPage.IndexIn(pages) == index == isCredits ? null : isCredits, cancellationToken),
            access, cancellationToken);

    private async Task<ComicPageEditOutcome> ChangeAsync(
        Guid issueId, Guid versionId, int index, Func<ComicPage, IReadOnlyList<ComicPage>, Task> save, MediaAccessFilter access, CancellationToken cancellationToken)
    {
        if (await comics.GetFactsAsync(issueId, access, cancellationToken) == null) return ComicPageEditOutcome.NotFound;
        if ((await comics.GetFilesAsync(issueId, cancellationToken)).FirstOrDefault(f => f.Id == versionId) is not { } file) return ComicPageEditOutcome.NotFound;

        using var inComic = logger.BeginScope(new LogSubject { Item = Path.GetFileName(file.Path), ItemId = issueId, Job = ReadingJobs.Panels });
        try
        {
            var pages = await reader.GetPagesAsync(file.Path, cancellationToken);
            if (pages.ElementAtOrDefault(index) is not { } page) return ComicPageEditOutcome.NotFound;
            await save(page, pages);
            logger.LogDebug("Page {Page} of comic {IssueId} was corrected by hand.", index + 1, issueId);
            return ComicPageEditOutcome.Saved;
        }
        catch (Exception ex) when (ex is BookFileException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not open {FilePath} to correct a page: {Reason}", file.Path, ex.Message);
            return ComicPageEditOutcome.NotFound;
        }
    }

    public static ComicPageEdit? For(ComicPage page, IReadOnlyList<ComicPageEdit> edits) =>
        edits.FirstOrDefault(edit => edit.PageName == page.Name && edit.PageWidth == page.Width && edit.PageHeight == page.Height);

    private static bool IsOnThePage(ComicPanel panel) =>
        panel is { Left: >= 0, Top: >= 0, Width: >= SmallestSide, Height: >= SmallestSide, Right: <= 1 + Slack, Bottom: <= 1 + Slack };
}

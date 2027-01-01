using Microsoft.EntityFrameworkCore;
using Vora.Application.Comics;
using Vora.Application.Comics.Panels;
using Vora.Domain.Entities.Comics;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class ComicPageEditRepository(VoraDbContext context) : IComicPageEditRepository
{
    public Task<List<ComicPageEdit>> ListAsync(Guid issueId, CancellationToken cancellationToken = default) =>
        context.ComicPageEdits.AsNoTracking().Where(e => e.ComicIssueId == issueId).ToListAsync(cancellationToken);

    public Task SavePanelsAsync(Guid issueId, ComicPage page, List<ComicPanel>? panels, CancellationToken cancellationToken = default) =>
        ChangeAsync(issueId, page, edit => edit.Panels = panels, cancellationToken);

    public Task SaveCreditsAsync(Guid issueId, ComicPage page, bool? isCredits, CancellationToken cancellationToken = default) =>
        ChangeAsync(issueId, page, edit => edit.IsCredits = isCredits, cancellationToken);

    private async Task ChangeAsync(Guid issueId, ComicPage page, Action<ComicPageEdit> change, CancellationToken cancellationToken)
    {
        var edit = await context.ComicPageEdits.FirstOrDefaultAsync(
            e => e.ComicIssueId == issueId && e.PageName == page.Name && e.PageWidth == page.Width && e.PageHeight == page.Height, cancellationToken);
        var isNew = edit == null;
        edit ??= new ComicPageEdit { ComicIssueId = issueId, PageName = page.Name, PageWidth = page.Width, PageHeight = page.Height };
        change(edit);
        edit.UpdatedAt = DateTime.UtcNow;

        var isEmpty = edit.Panels == null && edit.IsCredits == null;
        if (isNew && !isEmpty) context.ComicPageEdits.Add(edit);
        if (!isNew && isEmpty) context.ComicPageEdits.Remove(edit);
        await context.SaveChangesAsync(cancellationToken);
    }
}

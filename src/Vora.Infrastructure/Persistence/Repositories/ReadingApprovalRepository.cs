using Microsoft.EntityFrameworkCore;
using Vora.Application.Requests;
using Vora.Application.Requests.Approval;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class ReadingApprovalRepository(VoraDbContext context) : IReadingApprovalRepository
{
    private static readonly string[] ReadingTypes = [RequestTypes.EBook, RequestTypes.Audiobook, RequestTypes.Comic];

    public Task<int> CountTitlesRequestedAsync(Guid userId, DateTime since, string exceptExternalId, CancellationToken cancellationToken = default) =>
        context.MediaRequests.AsNoTracking()
            .Where(request => ReadingTypes.Contains(request.Type) && request.Status != RequestStatus.Denied && request.ExternalId != exceptExternalId)
            .Where(request => request.Requesters.Any(asked => asked.Profile.UserId == userId && asked.RequestedAt >= since))
            .Select(request => request.ExternalId)
            .Distinct()
            .CountAsync(cancellationToken);

    public Task<List<string>> GetAuthorsAsync(string nameWord, CancellationToken cancellationToken = default)
    {
        var word = nameWord.ToLowerInvariant();
        return context.Books.AsNoTracking()
            .Where(book => book.MissingSince == null && book.Authors != null && book.Authors.ToLower().Contains(word))
            .Select(book => book.Authors ?? string.Empty)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    public Task<string?> GetComicSeriesNameAsync(string seriesKey, CancellationToken cancellationToken = default) =>
        context.ComicSeries.AsNoTracking()
            .Where(series => (series.SeriesKey == seriesKey || series.OtherNames.Any(name => name.SeriesKey == seriesKey)) && series.Issues.Any(issue => issue.MissingSince == null))
            .OrderBy(series => series.Id)
            .Select(series => (string?)series.Title)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<SeriesOnShelf>> GetSeriesBeingReadAsync(Guid profileId, CancellationToken cancellationToken = default) =>
        context.BookSeries.AsNoTracking()
            .Where(series => series.Books.Any(book => context.UserReadingStates.Any(state =>
                state.ProfileId == profileId && state.MediaItemId == book.Id && (state.StartedAt != null || state.LastReadAt != null || state.TimesFinished > 0))))
            .OrderBy(series => series.Name)
            .ThenBy(series => series.Id)
            .Select(series => new SeriesOnShelf(
                series.Name,
                series.Books.Where(book => book.MissingSince == null).OrderBy(book => book.SeriesPosition).Select(book => book.Authors).FirstOrDefault(),
                series.Books.Where(book => book.MissingSince == null).Max(book => book.SeriesPosition)))
            .ToListAsync(cancellationToken);
}

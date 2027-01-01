using Microsoft.EntityFrameworkCore;
using Vora.Domain.Entities.Books;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

internal static class SeriesOrder
{
    public static IQueryable<Book> Unfinished(this IQueryable<Book> books, VoraDbContext context, Guid profileId)
    {
        var finished = context.UserReadingStates.Where(s => s.ProfileId == profileId && s.IsFinished);
        return books.Where(b => !finished.Any(s => s.MediaItemId == b.Id)
            && (b.WorkId == null || !context.Books.Any(o => o.WorkId == b.WorkId && finished.Any(s => s.MediaItemId == o.Id))));
    }

    public static IQueryable<Book> After(this IQueryable<Book> books, Guid? seriesId, decimal? position) =>
        books.Where(b => b.SeriesId == seriesId && b.SeriesPosition > position);

    public static IQueryable<Book> InSeriesOrder(this IQueryable<Book> books, BookFormat preferred) =>
        books
            .OrderBy(b => b.SeriesPosition == null)
            .ThenBy(b => b.SeriesPosition)
            .ThenBy(b => b.Format == preferred ? 0 : 1)
            .ThenBy(b => b.AddedAt)
            .ThenBy(b => b.Id);
}

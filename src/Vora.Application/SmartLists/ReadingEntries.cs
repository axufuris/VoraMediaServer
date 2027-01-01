using Vora.Application.Books;
using Vora.Application.Books.ViewModels;
using Vora.Application.Comics;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Media;
using Vora.Application.SmartLists.ViewModels;

namespace Vora.Application.SmartLists;

public static class ReadingEntries
{
    public static async Task<List<SmartListEntryVM>> LoadAsync(IBookRepository books, IComicRepository comics, IReadOnlyCollection<ReadingShelfPick> picks, Guid? profileId, MediaAccessFilter access)
    {
        var bookIds = Ids(ReadingShelfKind.Book, ReadingShelfKind.Audiobook);
        var seriesIds = Ids(ReadingShelfKind.ComicSeries);
        var issueIds = Ids(ReadingShelfKind.ComicIssue);

        var entries = new Dictionary<Guid, SmartListEntryVM>();
        if (bookIds.Count > 0) foreach (var book in await books.GetItemsAsync(bookIds, profileId, access)) entries[book.Id] = Entry(book);
        if (seriesIds.Count > 0) foreach (var series in await comics.GetSeriesItemsAsync(seriesIds, profileId, access)) entries[series.Id] = Entry(series);
        if (issueIds.Count > 0) foreach (var issue in await comics.GetIssueItemsAsync(issueIds, profileId, access)) entries[issue.Id] = Entry(issue);

        return picks.Where(p => entries.ContainsKey(p.Id)).Select(p => entries[p.Id]).ToList();

        List<Guid> Ids(params ReadingShelfKind[] kinds) => picks.Where(p => kinds.Contains(p.Kind)).Select(p => p.Id).Distinct().ToList();
    }

    public static SmartListEntryVM Entry(BookListItemVM book) => new()
    {
        Kind = SmartListEntryKind.Book,
        Id = book.Id,
        Title = book.Title,
        Subtitle = book.Authors,
        ImageUrl = book.CoverUrl,
        Book = book
    };

    public static SmartListEntryVM Entry(ComicSeriesListItemVM series) => new()
    {
        Kind = SmartListEntryKind.ComicSeries,
        Id = series.Id,
        Title = series.Title,
        Subtitle = series.Publisher,
        ImageUrl = series.CoverUrl,
        ComicSeries = series
    };

    public static SmartListEntryVM Entry(ComicIssueListItemVM issue) => new()
    {
        Kind = SmartListEntryKind.ComicIssue,
        Id = issue.Id,
        Title = issue.Title,
        Subtitle = issue.StoryTitle,
        ImageUrl = issue.CoverUrl,
        ComicIssue = issue
    };
}

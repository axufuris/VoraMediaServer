using Vora.Application.Books.Stats;
using Vora.Application.Comics;
using Vora.Application.Media;

namespace Vora.Application.Books.Activity;

public interface IReadingActivityRepository
{
    Task<Dictionary<Guid, string>> GetProfileNamesAsync(IReadOnlyCollection<Guid> profileIds, CancellationToken cancellationToken = default);
    Task<Dictionary<Guid, Guid>> GetWorksAsync(IReadOnlyCollection<Guid> bookIds, CancellationToken cancellationToken = default);
    Task<string?> GetChapterTitleAsync(Guid audiobookId, double seconds, CancellationToken cancellationToken = default);
}

public interface IReadingNowManager
{
    Task<List<ReadingNowVM>> ListAsync(CancellationToken cancellationToken = default);
}

public sealed class ReadingNowManager(IReadingActivity activity, IReadingActivityRepository repository, IBookRepository books, IComicRepository comics) : IReadingNowManager
{
    public async Task<List<ReadingNowVM>> ListAsync(CancellationToken cancellationToken = default)
    {
        var moments = activity.Current();
        if (moments.Count == 0) return [];

        var bookIds = moments.Where(m => m.Kind != ReadingKind.Comic).Select(m => m.ItemId).Distinct().ToList();
        var issueIds = moments.Where(m => m.Kind == ReadingKind.Comic).Select(m => m.ItemId).Distinct().ToList();
        var profiles = await repository.GetProfileNamesAsync(moments.Select(m => m.ProfileId).Distinct().ToList(), cancellationToken);
        var shelf = bookIds.Count == 0 ? [] : (await books.GetItemsAsync(bookIds, null, MediaAccessFilter.Everything, cancellationToken)).ToDictionary(b => b.Id);
        var issues = issueIds.Count == 0 ? [] : (await comics.GetIssueItemsAsync(issueIds, null, MediaAccessFilter.Everything, cancellationToken)).ToDictionary(i => i.Id);
        var works = bookIds.Count == 0 ? [] : await repository.GetWorksAsync(bookIds, cancellationToken);

        var rows = new List<ReadingNowVM>();
        foreach (var moment in moments)
        {
            if (!profiles.TryGetValue(moment.ProfileId, out var name)) continue;
            var partner = moments.FirstOrDefault(other => IsReadAlong(moment, other, works));
            if (partner != null && moment.Kind == ReadingKind.Audiobook) continue;

            var listening = moment.Kind == ReadingKind.Audiobook ? moment : partner;
            var row = new ReadingNowVM
            {
                ItemId = moment.ItemId,
                Kind = moment.Kind,
                ProfileId = moment.ProfileId,
                UserName = name,
                ClientName = moment.Device.ClientName,
                DeviceName = moment.Device.DeviceName,
                Progress = moment.Progress,
                PlaybackSpeed = listening?.PlaybackSpeed,
                IsReadAlong = partner != null || moment.Voice != null,
                Voice = moment.Voice,
                LastActiveAt = partner?.At > moment.At ? partner.At : moment.At
            };
            if (moment.Kind == ReadingKind.Comic)
            {
                if (!issues.TryGetValue(moment.ItemId, out var issue)) continue;
                row.Title = issue.Title;
                row.Detail = issue.SeriesTitle == issue.Title ? null : issue.SeriesTitle;
                row.CoverUrl = issue.CoverUrl;
                row.Page = moment.PageIndex + 1;
                row.PageCount = issue.PageCount > 0 ? issue.PageCount : null;
            }
            else
            {
                if (!shelf.TryGetValue(moment.ItemId, out var book)) continue;
                row.Title = book.Title;
                row.Detail = book.Authors;
                row.CoverUrl = book.CoverUrl;
                row.Page = moment.Place?.Position;
                row.Chapter = moment.Place?.Chapter;
                if (moment is { Kind: ReadingKind.Audiobook, PositionSeconds: { } seconds })
                {
                    row.PositionSeconds = seconds;
                    row.LengthSeconds = book.LengthSeconds;
                    row.Chapter = await repository.GetChapterTitleAsync(book.Id, seconds, cancellationToken);
                }
            }
            rows.Add(row);
        }
        return rows;
    }

    private static bool IsReadAlong(ReadingMoment one, ReadingMoment other, Dictionary<Guid, Guid> works) =>
        one.ProfileId == other.ProfileId
        && one.Device == other.Device
        && (one.Kind, other.Kind) is (ReadingKind.EBook, ReadingKind.Audiobook) or (ReadingKind.Audiobook, ReadingKind.EBook)
        && works.TryGetValue(one.ItemId, out var work)
        && works.TryGetValue(other.ItemId, out var otherWork)
        && work == otherWork;
}

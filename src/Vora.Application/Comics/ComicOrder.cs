using Vora.Application.Comics.Scanning;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Enums;

namespace Vora.Application.Comics;

public static class ComicOrder
{
    public static void Arrange(IReadOnlyCollection<ComicIssue> series)
    {
        var kinds = series.Where(i => i.MissingSince == null).Select(i => i.Kind).ToHashSet();
        var hasIssues = kinds.Contains(ComicIssueKind.Issue);
        var hasParts = hasIssues || kinds.Overlaps([ComicIssueKind.Chapter, ComicIssueKind.Volume, ComicIssueKind.Annual, ComicIssueKind.Special, ComicIssueKind.OneShot]);
        foreach (var issue in series)
        {
            issue.IsCollected = issue.Kind switch
            {
                ComicIssueKind.Volume => hasIssues,
                ComicIssueKind.TradePaperback or ComicIssueKind.Hardcover or ComicIssueKind.Omnibus or ComicIssueKind.GraphicNovel => hasParts,
                _ => false
            };
        }

        var startAtOne = series.Where(i => i.Kind == ComicIssueKind.Issue && i.SortNumber == 1 && i.MissingSince == null).Select(i => i.ComicRunId).ToHashSet();
        var place = 0;
        foreach (var issue in series
            .OrderBy(i => i.IsCollected)
            .ThenBy(i => i.ComicRun.StartYear ?? int.MaxValue)
            .ThenBy(i => i.ComicRun.VolumeNumber ?? int.MaxValue)
            .ThenBy(i => i.ComicRunId)
            .ThenBy(i => Section(i.Kind))
            .ThenBy(i => i.Kind == ComicIssueKind.Issue && i.SortNumber < 1 && startAtOne.Contains(i.ComicRunId))
            .ThenBy(i => i.SortNumber)
            .ThenBy(i => ComicTwins.IsTwin(i.IssueKey))
            .ThenBy(i => i.ReleaseDate)
            .ThenBy(i => i.Title, StringComparer.Ordinal)
            .ThenBy(i => i.Id))
        {
            issue.ReadingOrder = place++;
        }
    }

    private static int Section(ComicIssueKind kind) => kind switch
    {
        ComicIssueKind.Issue => 0,
        ComicIssueKind.Volume => 1,
        ComicIssueKind.Chapter => 2,
        ComicIssueKind.Annual => 3,
        ComicIssueKind.Special or ComicIssueKind.OneShot => 4,
        _ => 5
    };
}

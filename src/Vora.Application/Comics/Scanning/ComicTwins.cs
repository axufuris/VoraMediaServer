using Vora.Application.Books;
using Vora.Application.Comics.Names;

namespace Vora.Application.Comics.Scanning;

public sealed record ComicTwin(string IssueKey, IReadOnlyList<string> Files);

public sealed class ComicTwins(IComicScanRepository comics, IComicComparer comparer)
{
    public const string Mark = "|~";

    public static bool IsTwin(string issueKey) => issueKey.Contains(Mark, StringComparison.Ordinal);

    public async Task<ComicScanRecord> PlaceAsync(ComicScanRecord record, CancellationToken cancellationToken = default)
    {
        var key = record.Identity.IssueKey;
        if ((record.Identity.Number == null && record.Identity.VolumeNumber == null) || record.PageCount < ComicComparer.FewestPagesOfAComic) return record;

        var twins = (await comics.GetTwinsAsync(record, cancellationToken)).OrderBy(twin => twin.IssueKey != key).ThenBy(twin => twin.IssueKey, StringComparer.Ordinal).ToList();
        foreach (var twin in twins)
        {
            if (await IsAboutAsync(record.FilePath, twin, cancellationToken)) return Under(record, twin.IssueKey);
        }
        return twins.Any(twin => twin.IssueKey == key) ? Under(record, NewKey(record, twins)) : record;
    }

    private async Task<bool> IsAboutAsync(string path, ComicTwin twin, CancellationToken cancellationToken)
    {
        var files = twin.Files.Where(file => file == path || File.Exists(file)).OrderBy(ComicFileNames.CopyNumberOf).ThenBy(file => file, NaturalPathComparer.Instance).ToList();
        if (files.Count == 0 || files[0] == path) return files.Count == 0 || twin.Files.Contains(path);
        foreach (var file in files.Where(file => file != path))
        {
            if (await comparer.CompareAsync(path, file, cancellationToken) is { } same) return same;
        }
        return true;
    }

    private static string NewKey(ComicScanRecord record, List<ComicTwin> twins)
    {
        var name = BookNames.TitleKey(record.Inside.Comic);
        var start = $"{record.Identity.IssueKey}{Mark}{(name.Length > 0 && name != record.Identity.SeriesKey ? name : string.Empty)}";
        var taken = twins.Select(twin => twin.IssueKey).ToHashSet(StringComparer.Ordinal);
        return Enumerable.Range(1, twins.Count + 1).Select(number => number == 1 && !start.EndsWith(Mark, StringComparison.Ordinal) ? start : $"{start}{number + 1}").First(key => !taken.Contains(key));
    }

    private static ComicScanRecord Under(ComicScanRecord record, string issueKey)
    {
        if (!IsTwin(issueKey)) return record;
        var identity = record.Identity;
        var story = identity.StoryTitle ?? NameFrom(record);
        return record with
        {
            Identity = identity with { IssueKey = issueKey, StoryTitle = story, Title = story == null ? identity.Title : $"{identity.Title}: {story}" }
        };
    }

    private static string? NameFrom(ComicScanRecord record) =>
        record.Inside.Comic is { } name && name.Contains(' ') && BookNames.TitleKey(name) != record.Identity.SeriesKey ? name : null;
}

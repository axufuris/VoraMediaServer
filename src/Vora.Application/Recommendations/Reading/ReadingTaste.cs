using Vora.Application.SmartLists;

namespace Vora.Application.Recommendations.Reading;

public sealed class ReadingTaste
{
    private const int LibraryWorthCounting = 20;

    private readonly Dictionary<Guid, ReadingTitle> _titles;
    private readonly HashSet<Guid> _unreadIds;

    public ReadingTaste(ReadingFacts facts, ReadingShelfKind kind, Guid? libraryId)
    {
        Facts = facts;
        _titles = facts.Titles.ToDictionary(t => t.Id);
        Marked = facts.Marks
            .Where(m => _titles.ContainsKey(m.TitleId))
            .Select(m => new MarkedTitle(_titles[m.TitleId], m))
            .ToList();

        var seen = Marked.Where(m => m.Mark.IsStarted || m.Mark.Rating != null).Select(m => m.Title).ToList();
        var seenGroups = seen.Select(t => t.GroupId).ToHashSet();
        var startedSeries = seen.Where(t => t.SeriesId != null).Select(t => t.SeriesId).ToHashSet();
        Unread = facts.Titles
            .Where(t => t.Kind == kind && (libraryId == null || t.LibraryId == libraryId))
            .Where(t => !seenGroups.Contains(t.GroupId) && (t.SeriesId == null || !startedSeries.Contains(t.SeriesId)))
            .OrderByDescending(t => t.Rating.HasValue)
            .ThenByDescending(t => t.Rating)
            .ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.Id)
            .DistinctBy(t => t.GroupId)
            .ToList();
        _unreadIds = Unread.Select(t => t.Id).ToHashSet();
        CommonTopics = facts.Titles.Count < LibraryWorthCounting
            ? []
            : facts.Titles
                .SelectMany(t => t.Topics.Distinct(StringComparer.OrdinalIgnoreCase))
                .GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() * 2 > facts.Titles.Count)
                .Select(g => g.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public ReadingFacts Facts { get; }
    public IReadOnlyList<MarkedTitle> Marked { get; }
    public IReadOnlyList<ReadingTitle> Unread { get; }
    public IReadOnlySet<string> CommonTopics { get; }

    public bool IsUnread(Guid titleId) => _unreadIds.Contains(titleId);

    public IEnumerable<MarkedTitle> Recent => Marked
        .Where(m => m.Mark is { IsStarted: true, LastReadAt: not null } && !(m.Mark.Rating <= TasteRatings.Disliked))
        .OrderByDescending(m => m.Mark.LastReadAt)
        .DistinctBy(m => m.Title.GroupId);

    public IEnumerable<MarkedTitle> Loved => Marked
        .Where(m => m.Mark.Rating >= TasteRatings.Loved)
        .OrderByDescending(m => m.Mark.RatedAt ?? m.Mark.LastReadAt)
        .DistinctBy(m => m.Title.GroupId);

    public IEnumerable<string> TopTopics => Marked
        .Select(m => (m.Title, Weight: Weight(m.Mark)))
        .Where(m => m.Weight > 0)
        .GroupBy(m => m.Title.GroupId)
        .SelectMany(g => g
            .SelectMany(m => m.Title.Topics)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(topic => (Topic: topic, Weight: g.Max(m => m.Weight))))
        .Where(t => !CommonTopics.Contains(t.Topic))
        .GroupBy(t => t.Topic, StringComparer.OrdinalIgnoreCase)
        .OrderByDescending(g => g.Sum(t => t.Weight))
        .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
        .Select(g => g.Key);

    private static int Weight(ReadingMark mark) =>
        mark.Rating <= TasteRatings.Disliked ? 0 : mark.IsFavorite || mark.Rating >= TasteRatings.Loved ? 2 : 1;
}

public sealed record MarkedTitle(ReadingTitle Title, ReadingMark Mark);

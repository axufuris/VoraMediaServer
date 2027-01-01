using Vora.Application.Recommendations.Providers;
using Vora.Application.SmartLists;
using Vora.Plugins.Dtos;

namespace Vora.Application.Recommendations.Reading;

public static class ReadingRows
{
    public const int Candidates = 60;
    private const int SeedsTried = 10;
    private const int SharedPerson = 3;
    private const int LeastShared = 2;

    public static async Task<List<RecommendationListDto>> BuildAsync(ReadingTaste taste, ReadingShelfKind kind, Func<Guid, Task<List<Guid>>> nearest)
    {
        if (taste.Marked.Count == 0 && taste.Facts.FavoritePeople.Count == 0) return [];

        var seeds = new HashSet<Guid>();
        var recent = await SimilarAsync(taste, taste.Recent, LocalRecommendationProvider.WatchedRows, seeds, nearest,
            t => $"Because you {(t.Kind == ReadingShelfKind.Audiobook ? "listened to" : "read")} {t.Title}",
            t => $"Like {t.Title}, and not started yet.");
        var loved = await SimilarAsync(taste, taste.Loved, LocalRecommendationProvider.LovedRows, seeds, nearest,
            t => $"Because you rated {t.Title} highly",
            t => $"Titles like {t.Title}.");
        var topics = taste.TopTopics
            .Select(topic => Row($"Because you like {topic}", $"The best-rated {topic} titles you haven't started.",
                taste.Unread.Where(t => t.Topics.Contains(topic, StringComparer.OrdinalIgnoreCase))))
            .Where(row => row.LocalItemIds.Count >= LocalRecommendationProvider.MinItemsPerRow)
            .Take(LocalRecommendationProvider.GenreRows)
            .ToList();

        var rows = Interleave(recent, topics, loved)
            .Append(Row(FavoritesTitle(kind), "By the people you marked as favorites.",
                taste.Unread.Where(t => t.People.Any(taste.Facts.FavoritePeople.Contains))))
            .Append(Row(kind == ReadingShelfKind.Audiobook ? "Top rated you haven't heard" : "Top rated you haven't read", "The best-rated titles here you haven't started.",
                taste.Unread.Where(t => t.Rating != null)))
            .Where(row => row.LocalItemIds.Count > 0)
            .ToList();
        for (var i = 0; i < rows.Count; i++) rows[i].Weight = i + 1;
        return rows;
    }

    public static List<RecommendationListDto> Shown(IEnumerable<RecommendationListDto> rows, IReadOnlySet<Guid> openable)
    {
        var used = new HashSet<Guid>();
        var shown = new List<RecommendationListDto>();
        foreach (var row in rows.OrderBy(r => r.Weight))
        {
            var items = row.LocalItemIds.Where(id => openable.Contains(id) && !used.Contains(id)).Distinct().Take(LocalRecommendationProvider.ItemsPerRow).ToList();
            if (items.Count < (row.IsAi ? 1 : LocalRecommendationProvider.MinItemsPerRow)) continue;
            used.UnionWith(items);
            shown.Add(new RecommendationListDto { Title = row.Title, Description = row.Description, IsAi = row.IsAi, Weight = shown.Count + 1, LocalItemIds = items });
        }
        return shown;
    }

    public static List<Guid> Picks(IEnumerable<IEnumerable<Guid>> rows, IReadOnlySet<Guid> openable, int count)
    {
        var left = rows.Select(row => new Queue<Guid>(row.Where(openable.Contains))).ToList();
        var picks = new List<Guid>();
        var used = new HashSet<Guid>();
        while (picks.Count < count && left.Exists(row => row.Count > 0))
        {
            foreach (var row in left)
            {
                while (row.TryDequeue(out var id))
                {
                    if (!used.Add(id)) continue;
                    picks.Add(id);
                    break;
                }
                if (picks.Count == count) break;
            }
        }
        return picks;
    }

    private static async Task<List<RecommendationListDto>> SimilarAsync(
        ReadingTaste taste, IEnumerable<MarkedTitle> candidates, int wanted, HashSet<Guid> seeds, Func<Guid, Task<List<Guid>>> nearest,
        Func<ReadingTitle, string> title, Func<ReadingTitle, string> description)
    {
        var rows = new List<RecommendationListDto>();
        foreach (var (seed, _) in candidates.Where(c => !seeds.Contains(c.Title.GroupId)).Take(SeedsTried).ToList())
        {
            if (rows.Count == wanted) break;
            var ids = (await nearest(seed.Id)).Where(taste.IsUnread).ToList();
            if (ids.Count < LocalRecommendationProvider.MinItemsPerRow) ids = Alike(taste, seed);
            if (ids.Count < LocalRecommendationProvider.MinItemsPerRow) continue;
            seeds.Add(seed.GroupId);
            rows.Add(new RecommendationListDto { Title = title(seed), Description = description(seed), LocalItemIds = ids.Take(Candidates).ToList() });
        }
        return rows;
    }

    private static List<Guid> Alike(ReadingTaste taste, ReadingTitle seed)
    {
        var people = seed.People.ToHashSet();
        var topics = seed.Topics.Where(t => !taste.CommonTopics.Contains(t)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return taste.Unread
            .Select(t => (t.Id, Shared: (t.People.Any(people.Contains) ? SharedPerson : 0) + t.Topics.Distinct(StringComparer.OrdinalIgnoreCase).Count(topics.Contains)))
            .Where(t => t.Shared >= LeastShared)
            .OrderByDescending(t => t.Shared)
            .Select(t => t.Id)
            .ToList();
    }

    private static IEnumerable<RecommendationListDto> Interleave(params IReadOnlyList<RecommendationListDto>[] kinds) =>
        Enumerable.Range(0, kinds.Max(k => k.Count)).SelectMany(i => kinds.Where(k => i < k.Count).Select(k => k[i]));

    private static RecommendationListDto Row(string title, string description, IEnumerable<ReadingTitle> titles) =>
        new() { Title = title, Description = description, LocalItemIds = titles.Select(t => t.Id).Take(Candidates).ToList() };

    private static string FavoritesTitle(ReadingShelfKind kind) => kind switch
    {
        ReadingShelfKind.Audiobook => "More from your favorite authors and narrators",
        ReadingShelfKind.Book => "More from your favorite authors",
        _ => "More from your favorite creators"
    };
}

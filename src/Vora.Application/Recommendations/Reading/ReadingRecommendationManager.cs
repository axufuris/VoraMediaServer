using Microsoft.Extensions.Logging;
using Vora.Application.Ai;
using Vora.Application.Books;
using Vora.Application.Comics;
using Vora.Application.Media;
using Vora.Application.Recommendations.Providers;
using Vora.Application.Settings;
using Vora.Application.SmartLists;
using Vora.Plugins.Dtos;

namespace Vora.Application.Recommendations.Reading;

public interface IReadingRecommendationManager
{
    Task<List<ReadingRecommendationListVM>> GetForHomeAsync(Guid profileId, IReadOnlyCollection<ReadingShelfKind> kinds, MediaAccessFilter access, IReadOnlyCollection<Guid> excludedLibraryIds, CancellationToken cancellationToken = default);
    Task<List<ReadingRecommendationListVM>> GetForLibraryAsync(Guid profileId, Guid libraryId, IReadOnlyCollection<ReadingShelfKind> kinds, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<ReadingShelfPick>> GetPicksAsync(Guid profileId, ReadingShelfQuery query, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ForYouRebuildResult> RebuildAsync(ForYouRebuild rebuild, CancellationToken cancellationToken);
}

public class ReadingRecommendationManager(
    IReadingTasteRepository taste,
    IReadingAiRows aiRows,
    IRecommendationSnapshotRepository snapshots,
    IForYouRebuildQueue rebuilds,
    ISystemSettingsRepository settings,
    IBookRepository books,
    IComicRepository comics,
    TimeProvider time,
    ILogger<ReadingRecommendationManager> logger) : IReadingRecommendationManager
{
    public const int HomeRowTitles = 20;
    private const int NearestAsked = 200;

    private static readonly ReadingShelfKind[] Kinds = [ReadingShelfKind.Book, ReadingShelfKind.Audiobook, ReadingShelfKind.ComicSeries];

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<List<ReadingRecommendationListVM>> GetForHomeAsync(Guid profileId, IReadOnlyCollection<ReadingShelfKind> kinds, MediaAccessFilter access, IReadOnlyCollection<Guid> excludedLibraryIds, CancellationToken cancellationToken = default)
    {
        var lists = new List<ReadingRecommendationListVM>();
        foreach (var kind in Kinds.Where(kinds.Contains))
        {
            var query = new ReadingShelfQuery { Kinds = [kind], ExcludedLibraryIds = excludedLibraryIds, Limit = HomeRowTitles };
            var entries = await ReadingEntries.LoadAsync(books, comics, await GetPicksAsync(profileId, query, access, cancellationToken), profileId, access);
            if (entries.Count == 0) continue;
            lists.Add(new ReadingRecommendationListVM { Title = HomeTitle(kind), Type = kind, Weight = lists.Count + 1, Entries = entries });
        }
        return lists;
    }

    public async Task<List<ReadingRecommendationListVM>> GetForLibraryAsync(Guid profileId, Guid libraryId, IReadOnlyCollection<ReadingShelfKind> kinds, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (await taste.GetLibraryKindAsync(libraryId, cancellationToken) is not { } kind || !kinds.Contains(kind)) return [];

        var rows = await RowsAsync(profileId, libraryId, kind, withAi: true, cancellationToken);
        var openable = await taste.GetOpenableAsync(Ids(rows), access, [libraryId], [], cancellationToken);
        var shown = ReadingRows.Shown(rows.Where(r => r.IsAi), openable).Concat(ReadingRows.Shown(rows.Where(r => !r.IsAi), openable)).ToList();
        var entries = (await ReadingEntries.LoadAsync(books, comics, shown.SelectMany(r => r.LocalItemIds).Distinct().Select(id => new ReadingShelfPick(id, kind)).ToList(), profileId, access))
            .ToDictionary(e => e.Id);

        return shown
            .Select((row, i) => new ReadingRecommendationListVM
            {
                Title = row.Title,
                Description = row.Description,
                IsAi = row.IsAi,
                Type = kind,
                Weight = i + 1,
                Entries = row.LocalItemIds.Where(entries.ContainsKey).Select(id => entries[id]).ToList()
            })
            .Where(row => row.Entries.Count > 0)
            .ToList();
    }

    public async Task<List<ReadingShelfPick>> GetPicksAsync(Guid profileId, ReadingShelfQuery query, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var byKind = new List<List<ReadingShelfPick>>();
        foreach (var kind in Kinds.Where(query.Kinds.Contains))
        {
            var rows = await RowsAsync(profileId, null, kind, withAi: false, cancellationToken);
            if (rows.Count == 0) continue;
            var openable = await taste.GetOpenableAsync(Ids(rows), access, query.LibraryIds, query.ExcludedLibraryIds, cancellationToken);
            byKind.Add(ReadingRows.Picks(rows.Select(r => r.LocalItemIds), openable, query.Limit).Select(id => new ReadingShelfPick(id, kind)).ToList());
        }
        return Enumerable.Range(0, byKind.Select(k => k.Count).DefaultIfEmpty(0).Max())
            .SelectMany(i => byKind.Where(k => i < k.Count).Select(k => k[i]))
            .Take(query.Limit)
            .ToList();
    }

    public async Task<ForYouRebuildResult> RebuildAsync(ForYouRebuild rebuild, CancellationToken cancellationToken)
    {
        if (ReadingForYouBuild.Parse(rebuild.ProviderId) is not { } build) return ForYouRebuildResult.NoProvider;

        var startedAt = Now;
        var rows = build.IsAi
            ? await aiRows.BuildAsync(rebuild.ProfileId, build.Kind, rebuild.LibraryId, cancellationToken)
            : await BuildAsync(rebuild.ProfileId, build.Kind, rebuild.LibraryId, cancellationToken);
        if (build.IsAi && rows.Count == 0)
        {
            await snapshots.DeleteAsync(rebuild.ProfileId, rebuild.LibraryId, rebuild.ProviderId);
            return ForYouRebuildResult.NothingKept;
        }

        await snapshots.SaveAsync(rebuild.ProfileId, rebuild.LibraryId, rebuild.ProviderId, rows, startedAt);
        return ForYouRebuildResult.Stored;
    }

    private async Task<List<RecommendationListDto>> RowsAsync(Guid profileId, Guid? libraryId, ReadingShelfKind kind, bool withAi, CancellationToken cancellationToken)
    {
        var builds = new List<ReadingForYouBuild>();
        if (withAi && await IsOnAsync(AiConnection.PluginId)) builds.Add(new ReadingForYouBuild(kind, IsAi: true));
        if (await IsOnAsync(LocalRecommendationProvider.PluginId)) builds.Add(new ReadingForYouBuild(kind, IsAi: false));
        if (builds.Count == 0) return [];

        var stored = await snapshots.GetAsync(profileId, libraryId, builds.Select(b => b.Id).ToList(), withLastActivity: false);
        var lastActivity = await taste.GetLastActivityAsync(profileId, cancellationToken);
        var rows = new List<RecommendationListDto>();
        foreach (var build in builds)
        {
            var found = stored.Providers.FirstOrDefault(p => p.ProviderId == build.Id);
            if (found == null && !build.IsAi)
            {
                rows.AddRange(await BuildWhileWaitingAsync(profileId, libraryId, build, cancellationToken));
                continue;
            }
            if (found == null || RecommendationFreshness.IsStale(build.IsAi, found.GeneratedAt, lastActivity, Now))
            {
                rebuilds.TryQueue(new ForYouRebuild(profileId, libraryId, build.Id));
            }
            if (found != null) rows.AddRange(found.Rows);
        }
        return rows;
    }

    private async Task<List<RecommendationListDto>> BuildWhileWaitingAsync(Guid profileId, Guid? libraryId, ReadingForYouBuild build, CancellationToken cancellationToken)
    {
        var startedAt = Now;
        var rows = await BuildAsync(profileId, build.Kind, libraryId, cancellationToken);
        try
        {
            await snapshots.SaveAsync(profileId, libraryId, build.Id, rows, startedAt);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not store the For You rows of {Build} for profile {Profile}; they are built again next time.", build.Id, profileId);
        }
        return rows;
    }

    private async Task<List<RecommendationListDto>> BuildAsync(Guid profileId, ReadingShelfKind kind, Guid? libraryId, CancellationToken cancellationToken)
    {
        var read = new ReadingTaste(await taste.GetFactsAsync(profileId, kind, cancellationToken), kind, libraryId);
        return await ReadingRows.BuildAsync(read, kind, seedId => taste.GetNearestAsync(seedId, kind, libraryId, NearestAsked, cancellationToken));
    }

    private async Task<bool> IsOnAsync(string pluginId) => await settings.GetPluginSettingAsync(pluginId, "is_enabled") != "false";

    private static List<Guid> Ids(IEnumerable<RecommendationListDto> rows) => rows.SelectMany(r => r.LocalItemIds).Distinct().ToList();

    private static string HomeTitle(ReadingShelfKind kind) => kind switch
    {
        ReadingShelfKind.Book => "For You in Books",
        ReadingShelfKind.Audiobook => "For You in Audiobooks",
        _ => "For You in Comics"
    };
}

using Microsoft.EntityFrameworkCore;
using Pgvector.EntityFrameworkCore;
using Vora.Application.Recommendations;
using Vora.Application.Ai;
using Vora.Application.Ai.Dtos;
using Vora.Application.Ai.ViewModels;
using Vora.Application.Books.Scanning;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Ai;

namespace Vora.Infrastructure.Persistence.Repositories;

public class OpenAiRecommendationRepository(VoraDbContext context) : IOpenAiRecommendationRepository
{
    private const double CosineDistanceThreshold = 0.80;
    private const int ComicTopicsDescribed = 15;

    // Shows by their own name rather than the last episode's: "Pilot (2019)"
    // told the model nothing, and most of a profile's plays are episodes.
    public async Task<TasteContext> GetTasteContextAsync(Guid profileId, Guid? libraryId, int recentCount, int lovedCount)
    {
        var titles = await RecommendationQueries.WatchedTitlesAsync(context, profileId, libraryId, MediaCapabilities.MayBeSentToAi);
        static string Name(WatchedTitle t) => t.Year.HasValue ? $"{t.Title} ({t.Year})" : t.Title;

        var recent = titles
            .Where(t => t.LastWatchedAt.HasValue && !(t.Rating <= TasteRatings.Disliked))
            .OrderByDescending(t => t.LastWatchedAt)
            .Take(recentCount)
            .ToList();
        var loved = titles
            .Where(t => t.Rating >= TasteRatings.Loved && !recent.Contains(t))
            .OrderByDescending(t => t.Rating)
            .ThenByDescending(t => t.RatedAt)
            .Take(lovedCount)
            .ToList();

        return new TasteContext(recent.Select(Name).ToList(), loved.Select(Name).ToList(), await RecommendationQueries.TitleKindAsync(context, libraryId));
    }

    public async Task LogAiUsageAsync(AiUsageLog log)
    {
        await context.AiUsageLogs.AddAsync(log);
        await context.SaveChangesAsync();
    }

    public async Task<List<Guid>> VectorSearchUnwatchedMediaAsync(Guid profileId, Guid? libraryId, float[] searchVector, int limit, string embeddingModel)
    {
        var pgVector = new Pgvector.Vector(searchVector);
        var unstampedCounts = AiConnection.IsLegacyStamp(embeddingModel);

        var query = context.Set<MediaItemEmbedding>()
            .AsNoTracking()
            .Where(e => e.Embedding != null)
            .Where(e => e.Model == embeddingModel || (unstampedCounts && e.Model == null))
            .Where(MediaCapabilities.IsBrowsableTitle.On((MediaItemEmbedding e) => e.MediaItem));

        if (libraryId.HasValue)
        {
            query = query.Where(e => e.MediaItem.LibraryId == libraryId.Value);
        }

        query = query
            .Where(RecommendationQueries.Untouched(context, profileId).On((MediaItemEmbedding e) => e.MediaItem))
            .Where(e => e.MediaItem.MissingSince == null);

        return VectorSearch.WithinDistance(await VectorSearch.WideAsync(context, limit * 10, () => query
            .OrderBy(e => e.Embedding!.CosineDistance(pgVector))
            .Take(limit)
            .Select(e => new VectorSearch.Hit(e.MediaItemId, e.Embedding!.CosineDistance(pgVector)))
            .ToListAsync()), CosineDistanceThreshold);
    }

    public async Task<List<MediaItemForEmbeddingDto>> GetMediaItemsMissingEmbeddingsAsync(int batchSize, string embeddingModel)
    {
        var unstampedCounts = AiConnection.IsLegacyStamp(embeddingModel);

        var items = await context.MediaItems
            .AsNoTracking()
            .Where(MediaCapabilities.IsRecommendedByMeaning)
            .Where(MediaCapabilities.MayBeSentToAi)
            .Where(m => !(m is ComicSeries) || m.MissingSince == null)
            .Where(m => !context.MediaItemEmbeddings.Any(e =>
                e.MediaItemId == m.Id && (e.Model == embeddingModel || (unstampedCounts && e.Model == null))))
            .OrderBy(m => m.Id)
            .Take(batchSize)
            .AsSplitQuery()
            .Select(MediaItemForEmbeddingDto.Projection)
            .ToListAsync();
        await DescribeReadingAsync(items);
        return items;
    }

    private async Task DescribeReadingAsync(List<MediaItemForEmbeddingDto> items)
    {
        var ids = items.Select(i => i.Id).ToList();
        var genres = await context.Books.AsNoTracking()
            .Where(b => ids.Contains(b.Id) && b.GenreNames != null)
            .Select(b => new { b.Id, b.GenreNames })
            .ToDictionaryAsync(b => b.Id, b => b.GenreNames ?? []);
        var issues = context.ComicIssues.AsNoTracking().Where(i => ids.Contains(i.ComicSeriesId) && i.MissingSince == null);
        var topics = (await issues
                .SelectMany(i => i.Topics.Select(t => new { i.ComicSeriesId, t.ComicTopic.Name }))
                .GroupBy(t => t)
                .Select(g => new { g.Key.ComicSeriesId, g.Key.Name, Count = g.Count() })
                .ToListAsync())
            .GroupBy(t => t.ComicSeriesId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(t => t.Count).ThenBy(t => t.Name).Take(ComicTopicsDescribed).Select(t => t.Name).ToList());
        var comicGenres = (await issues
                .Where(i => i.Keywords != null && i.Keywords.Count > 0)
                .Select(i => new { i.ComicSeriesId, i.Keywords })
                .Distinct()
                .ToListAsync())
            .GroupBy(i => i.ComicSeriesId)
            .ToDictionary(g => g.Key, g => g.SelectMany(i => i.Keywords ?? []).Distinct(StringComparer.OrdinalIgnoreCase).Take(FileGenres.Most).ToList());
        var stories = (await issues
                .Where(i => i.Overview != null && !issues.Any(e => e.ComicSeriesId == i.ComicSeriesId && e.Overview != null && e.ReadingOrder < i.ReadingOrder))
                .Select(i => new { i.ComicSeriesId, i.ReadingOrder, i.Overview, i.Writers })
                .ToListAsync())
            .GroupBy(i => i.ComicSeriesId)
            .ToDictionary(g => g.Key, g => g.MinBy(i => i.ReadingOrder));

        foreach (var item in items)
        {
            if (genres.TryGetValue(item.Id, out var names)) item.Genres = names;
            if (comicGenres.TryGetValue(item.Id, out var named)) item.Genres = named;
            if (topics.TryGetValue(item.Id, out var known)) item.Genres = [.. item.Genres, .. known];
            if (!stories.TryGetValue(item.Id, out var first) || first == null) continue;
            item.Overview ??= first.Overview;
            if (item.Cast.Count == 0 && first.Writers != null) item.Cast = [first.Writers];
        }
    }

    public async Task SaveEmbeddingsAsync(List<MediaItemEmbedding> embeddings)
    {
        await EmbeddingWrites.UpsertAsync(context, embeddings);
    }

    public Task<int> RemoveEmbeddingsKeptFromAiAsync() =>
        context.MediaItemEmbeddings
            .Where(MediaCapabilities.MayBeSentToAi.Not().On((MediaItemEmbedding e) => e.MediaItem))
            .ExecuteDeleteAsync();

    public Task<bool> IsAiEnabledForProfileAsync(Guid profileId) =>
        context.UserProfiles
            .AsNoTracking()
            .Where(p => p.Id == profileId)
            .Select(p => p.User.EnableAiRecommendations)
            .FirstOrDefaultAsync();

    public async Task<AiStatsDashboardVM> GetAiStatsDashboardAsync(DateTime? startDate, DateTime? endDate, int page, int pageSize, string? pluginId)
    {
        var query = context.AiUsageLogs.AsNoTracking().AsQueryable();

        if (startDate.HasValue)
        {
            query = query.Where(l => l.Timestamp >= startDate.Value.ToUniversalTime());
        }

        if (endDate.HasValue)
        {
            query = query.Where(l => l.Timestamp < endDate.Value.AddDays(1).ToUniversalTime());
        }

        if (!string.IsNullOrEmpty(pluginId))
        {
            query = query.Where(l => l.PluginId == pluginId);
        }

        var dailyStats = await query
            .GroupBy(l => new { l.Timestamp.Date, l.ModelUsed })
            .Select(g => new DailyAiStatVM
            {
                Date = g.Key.Date,
                ModelUsed = g.Key.ModelUsed,
                PromptTokens = g.Sum(l => l.PromptTokens),
                CompletionTokens = g.Sum(l => l.CompletionTokens)
            })
            .OrderBy(d => d.Date)
            .ToListAsync();

        var totalCount = await query.CountAsync();
        var logs = await query
            .OrderByDescending(l => l.Timestamp)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(AiUsageLogVM.Projection)
            .ToListAsync();

        return new AiStatsDashboardVM
        {
            DailyStats = dailyStats,
            Logs = logs,
            TotalLogs = totalCount
        };
    }
}

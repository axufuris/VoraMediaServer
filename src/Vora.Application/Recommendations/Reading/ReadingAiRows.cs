using Vora.Application.Ai;
using Vora.Application.Recommendations.Providers;
using Vora.Application.SmartLists;
using Vora.Plugins.Dtos;

namespace Vora.Application.Recommendations.Reading;

public interface IReadingAiRows
{
    Task<List<RecommendationListDto>> BuildAsync(Guid profileId, ReadingShelfKind kind, Guid? libraryId, CancellationToken cancellationToken);
}

public class ReadingAiRows(IReadingTasteRepository taste, IOpenAiRecommendationRepository accounts, IOpenAiClient openAi) : IReadingAiRows
{
    private const int NearestAsked = 200;

    public async Task<List<RecommendationListDto>> BuildAsync(Guid profileId, ReadingShelfKind kind, Guid? libraryId, CancellationToken cancellationToken)
    {
        if (!await accounts.IsAiEnabledForProfileAsync(profileId)) return [];
        var model = await openAi.GetEmbeddingModelAsync();
        if (string.IsNullOrEmpty(model) || !await openAi.IsConfiguredAsync()) return [];

        var read = new ReadingTaste(await taste.GetFactsAsync(profileId, kind, cancellationToken), kind, libraryId);
        var recent = read.Recent.Take(OpenAiRecommendationProvider.RecentTitles).Select(m => m.Title).ToList();
        var loved = read.Loved.Select(m => m.Title).Where(t => !recent.Contains(t)).Take(OpenAiRecommendationProvider.LovedTitles).ToList();
        if (read.Unread.Count == 0 || (recent.Count == 0 && loved.Count == 0)) return [];

        var answer = await openAi.CompleteJsonAsync(AiConnection.PluginId, Prompt(kind, recent, loved), cancellationToken, profileId: profileId);
        var categories = OpenAiRecommendationProvider.ParseCategories(answer);
        if (categories.Count == 0) return [];

        var vectors = await openAi.EmbedAsync(AiConnection.PluginId, categories.Select(c => $"{c.Title} {c.Description} {c.Vibe_Keywords}").ToList(), cancellationToken);
        var rows = new List<RecommendationListDto>();
        foreach (var (category, vector) in categories.Zip(vectors ?? []))
        {
            if (vector == null) continue;
            var ids = (await taste.GetNearestAsync(vector, model, kind, libraryId, NearestAsked, cancellationToken)).Where(read.IsUnread).Take(ReadingRows.Candidates).ToList();
            if (ids.Count == 0) continue;
            rows.Add(new RecommendationListDto { Title = category.Title, Description = category.Description, IsAi = true, Weight = rows.Count + 1, LocalItemIds = ids });
        }
        return rows;
    }

    internal static string Prompt(ReadingShelfKind kind, IReadOnlyList<ReadingTitle> recent, IReadOnlyList<ReadingTitle> loved)
    {
        var (holds, verb) = kind switch
        {
            ReadingShelfKind.Audiobook => ("audiobooks", "listened to or read"),
            ReadingShelfKind.Book => ("books", "read or listened to"),
            _ => ("comics and manga", "read")
        };
        var known = new List<string>();
        if (recent.Count > 0) known.Add($"They recently {verb}: {string.Join(", ", recent.Select(Name))}.");
        if (loved.Count > 0) known.Add($"They rated these highly: {string.Join(", ", loved.Select(Name))}.");
        return $"You are a curator of {holds}. {string.Join(" ", known)}" +
               $" Invent {OpenAiRecommendationProvider.Categories} highly specific, creative recommendation category titles for {holds} (e.g. 'Gothic Houses', 'Cozy Mysteries') they would love, each different from the others. " +
               "Output valid JSON ONLY: { \"categories\": [ { \"title\": \"...\", \"description\": \"...\", \"vibe_keywords\": \"...\" } ] }";
    }

    private static string Name(ReadingTitle title) => title.Byline == null ? title.Title : $"{title.Title} by {title.Byline}";
}

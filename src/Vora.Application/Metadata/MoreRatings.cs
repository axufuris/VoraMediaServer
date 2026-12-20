using Vora.Domain.Entities.Media;

namespace Vora.Application.Metadata;

public static class MoreRatings
{
    public static List<ThirdPartyScore> Merge(IReadOnlyList<ThirdPartyScore> stored, IReadOnlyList<FetchedScore> fetched)
    {
        var scores = new List<ThirdPartyScore>();
        foreach (var score in fetched)
        {
            if (score.Value is decimal value)
            {
                scores.Add(new ThirdPartyScore(score.Source, value));
            }
            else if (!score.WasAsked && stored.FirstOrDefault(kept => kept.Name == score.Source) is { } kept)
            {
                scores.Add(kept);
            }
        }
        return scores;
    }
}

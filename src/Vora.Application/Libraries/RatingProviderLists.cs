namespace Vora.Application.Libraries;

public static class RatingProviderLists
{
    public static List<string> More(string? rating1ProviderId, string? rating2ProviderId, IEnumerable<string>? requested)
    {
        var taken = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(rating1ProviderId)) taken.Add(rating1ProviderId.Trim());
        if (!string.IsNullOrWhiteSpace(rating2ProviderId)) taken.Add(rating2ProviderId.Trim());

        var more = new List<string>();
        foreach (var providerId in requested ?? [])
        {
            if (string.IsNullOrWhiteSpace(providerId)) continue;
            var trimmed = providerId.Trim();
            if (taken.Add(trimmed)) more.Add(trimmed);
        }
        return more;
    }
}

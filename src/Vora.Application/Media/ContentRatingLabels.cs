namespace Vora.Application.Media;

public static class ContentRatingLabels
{
    public static readonly IReadOnlyList<string> UnratedUpper = ["NR", "NOT RATED", "UNRATED", "UR"];

    public static bool IsUnrated(string? rating) =>
        string.IsNullOrWhiteSpace(rating) || UnratedUpper.Contains(rating.Trim().ToUpperInvariant());
}

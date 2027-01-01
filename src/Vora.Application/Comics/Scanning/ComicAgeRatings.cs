namespace Vora.Application.Comics.Scanning;

public static class ComicAgeRatings
{
    public static string? FromComicInfo(string? rating) => rating?.Trim().ToLowerInvariant() switch
    {
        "everyone" or "early childhood" or "kids to adults" or "g" or "all ages" => "All Ages",
        "everyone 10+" or "pg" => "Kids 10+",
        "teen" or "teen+" => "Teen 13+",
        "m" or "ma15+" or "mature 17+" => "Mature 17+",
        "adults only 18+" or "r18+" or "x18+" => "Adult 18+",
        _ => null
    };
}

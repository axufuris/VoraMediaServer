namespace Vora.Application.Books;

public static class BookAgeRatings
{
    public static readonly IReadOnlyList<string> All =
        ["All Ages", "Kids 7+", "Kids 10+", "Teen 13+", "Mature 17+", "Adult 18+"];

    public static string? Known(string? rating) =>
        All.FirstOrDefault(known => string.Equals(known, rating?.Trim(), StringComparison.OrdinalIgnoreCase));
}

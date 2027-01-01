using Vora.Application.Comics.Scanning;
using Vora.Domain.Enums;

namespace Vora.Application.Comics.Details;

public static class ComicCreditRoles
{
    private static readonly (string Word, MediaCastRole Role)[] Words =
    [
        ("cover", MediaCastRole.CoverArtist),
        ("translat", MediaCastRole.Translator),
        ("letter", MediaCastRole.Letterer),
        ("color", MediaCastRole.Colorist),
        ("colour", MediaCastRole.Colorist),
        ("edit", MediaCastRole.Editor),
        ("pencil", MediaCastRole.Penciller),
        ("artist", MediaCastRole.Penciller),
        ("illustrat", MediaCastRole.Penciller),
        ("breakdown", MediaCastRole.Penciller),
        ("layout", MediaCastRole.Penciller),
        ("ink", MediaCastRole.Inker),
        ("finish", MediaCastRole.Inker),
        ("embellish", MediaCastRole.Inker),
        ("writ", MediaCastRole.Writer),
        ("script", MediaCastRole.Writer),
        ("plot", MediaCastRole.Writer),
        ("story", MediaCastRole.Writer)
    ];

    public static MediaCastRole From(IEnumerable<string> roles) =>
        roles.Aggregate(MediaCastRole.None, (known, role) => known | Words.FirstOrDefault(w => role.Contains(w.Word, StringComparison.OrdinalIgnoreCase)).Role);

    public static string? AgeRating(string? rating) => rating?.Trim().ToLowerInvariant() switch
    {
        "teen plus" => ComicAgeRatings.FromComicInfo("teen+"),
        "mature" => ComicAgeRatings.FromComicInfo("mature 17+"),
        "explicit" => ComicAgeRatings.FromComicInfo("adults only 18+"),
        _ => ComicAgeRatings.FromComicInfo(rating)
    };
}

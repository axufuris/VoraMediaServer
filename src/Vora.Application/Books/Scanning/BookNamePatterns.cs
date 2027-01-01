using Vora.Application.Comics.Names;
using Vora.Domain.Enums;

namespace Vora.Application.Books.Scanning;

public static class BookNamePatterns
{
    public static string? ProblemWith(LibraryType type, string? pattern) => type switch
    {
        LibraryType.EBook => EbookPathNames.ProblemWith(pattern),
        LibraryType.Audiobook => AudiobookPathNames.ProblemWith(pattern),
        LibraryType.Comic => ComicPatternNames.ProblemWith(pattern),
        _ => null
    };
}

using System.Text.Json.Serialization;

namespace Vora.Application.Books.Recaps;

internal sealed record ListedCharacter(string Name, IReadOnlyList<string> AlsoCalled, string About);

internal static class CharacterPrompts
{
    public const int Most = 60;

    private const int MostNames = 6;

    public static string ForList(string soFar) => $$"""
        List the characters of a book for someone who is part way through it. Below are notes on the people in the parts they have read, in order, and sometimes the last pages they read.
        {{RecapPrompts.Rules}}
        Give up to {{Most}} characters, the most important first, and each one once: when the text shows that two names are the same person, join them and put the other names in "also". Never join two people because you know it from elsewhere.
        Write every name exactly as the text does. Call a narrator without a name "the narrator".
        For each, say in one or two short sentences who they are and how they are related to the others, as far as the reader knows now. For a book that is not a story, list the people it is about. Give an empty list when there are none.
        {"characters": [{"name": "…", "also": ["…"], "about": "…"}]}

        BEGIN
        {{soFar}}
        END
        """;

    public static IReadOnlyList<ListedCharacter>? Read(string? answer)
    {
        if (RecapPrompts.Parse<ListAnswer>(answer) is not { Characters: { } characters }) return null;
        return characters
            .Where(one => !string.IsNullOrWhiteSpace(one?.Name) && !string.IsNullOrWhiteSpace(one.About))
            .Select(one => new ListedCharacter(
                RecapPrompts.Shorten((one?.Name ?? string.Empty).Trim(), RecapPrompts.LongestName),
                Names(one?.Also, one?.Name),
                RecapPrompts.Shorten((one?.About ?? string.Empty).Trim(), RecapPrompts.LongestAbout)))
            .DistinctBy(one => one.Name, StringComparer.OrdinalIgnoreCase)
            .Take(Most)
            .ToList();
    }

    private static List<string> Names(IReadOnlyList<string?>? names, string? name) =>
        (names ?? [])
            .Where(other => !string.IsNullOrWhiteSpace(other))
            .Select(other => RecapPrompts.Shorten((other ?? string.Empty).Trim(), RecapPrompts.LongestName))
            .Where(other => !string.Equals(other, name?.Trim(), StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MostNames)
            .ToList();

    private sealed record CharacterAnswer(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("also")] IReadOnlyList<string?>? Also,
        [property: JsonPropertyName("about")] string? About);

    private sealed record ListAnswer([property: JsonPropertyName("characters")] IReadOnlyList<CharacterAnswer?>? Characters);
}

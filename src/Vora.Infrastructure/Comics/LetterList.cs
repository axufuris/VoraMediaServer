namespace Vora.Infrastructure.Comics;

internal static class LetterList
{
    private const string Heading = "character_dict:";

    public static string[] Read(IEnumerable<string> lines)
    {
        var letters = lines
            .SkipWhile(line => line.Trim() != Heading)
            .Skip(1)
            .TakeWhile(line => line.TrimStart().StartsWith("- ", StringComparison.Ordinal))
            .Select(line => Unquoted(line[(line.IndexOf("- ", StringComparison.Ordinal) + 2)..]));
        return ["", .. letters, " "];
    }

    private static string Unquoted(string value) => value switch
    {
        ['\'', .. var inside, '\''] => inside.Replace("''", "'", StringComparison.Ordinal),
        ['"', .. var inside, '"'] => inside.Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal),
        _ => value
    };
}

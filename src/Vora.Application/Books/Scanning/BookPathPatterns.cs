using System.Globalization;
using System.Text.RegularExpressions;

namespace Vora.Application.Books.Scanning;

internal static class BookPathPatterns
{
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    public static Regex Compile(string pattern) =>
        new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);

    public static string? ProblemWith(string? pattern, params string[] titleGroups)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return null;
        try
        {
            return Compile(pattern.Trim()).GetGroupNames().Intersect(titleGroups).Any()
                ? null
                : $"The pattern needs a group named {string.Join(" or ", titleGroups)}, such as (?<Title>.+).";
        }
        catch (ArgumentException ex)
        {
            return $"The pattern isn't a valid regular expression: {ex.Message}";
        }
    }

    public static Match? Match(Regex pattern, string path)
    {
        try
        {
            return pattern.Match(path) is { Success: true } match ? match : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    public static string? Group(Match match, string name) =>
        match.Groups[name] is { Success: true } group && !string.IsNullOrWhiteSpace(group.Value) ? group.Value.Trim() : null;

    public static decimal? Number(string? text) =>
        decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) && number < 100000 ? number : null;
}

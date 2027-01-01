namespace Vora.Plugins.Dtos;

public static class DiscoverySections
{
    public const string Screen = "Screen";
    public const string EBook = "EBook";
    public const string Audiobook = "Audiobook";
    public const string Comic = "Comic";

    public static readonly IReadOnlyList<string> Reading = [EBook, Audiobook, Comic];

    public static bool IsReading(string section) => Reading.Contains(section);
}

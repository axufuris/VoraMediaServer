namespace Vora.Application.Comics;

public static class ComicCreditsPage
{
    private const int FewestPages = 4;
    private const double Most = 0.8;
    private static readonly string[] BelongsToTheComic = ["cover", "back", "end", "last"];

    public static int? IndexIn(IReadOnlyList<ComicPage> pages)
    {
        if (pages.Count < FewestPages) return null;

        var last = StartOf(pages[^1].Name);
        if (last.Length == 0 || BelongsToTheComic.Any(word => last.Contains(word, StringComparison.OrdinalIgnoreCase))) return null;

        var others = pages.SkipLast(1).GroupBy(page => StartOf(page.Name), StringComparer.OrdinalIgnoreCase).OrderByDescending(start => start.Count()).First();
        return others.Count() >= Most * (pages.Count - 1) && !others.Key.Equals(last, StringComparison.OrdinalIgnoreCase) ? pages[^1].Index : null;
    }

    private static string StartOf(string name)
    {
        var file = Path.GetFileNameWithoutExtension(name.Split('/', '\\')[^1]);
        return new string(file.TakeWhile(character => !char.IsAsciiDigit(character)).ToArray()).Trim(' ', '-', '_', '.');
    }
}

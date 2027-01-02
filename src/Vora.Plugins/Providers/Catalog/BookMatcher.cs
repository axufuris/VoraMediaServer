using Vora.Plugins.Dtos;

namespace Vora.Plugins.Providers.Catalog;

internal static class BookMatcher
{
    public static BookMetadata? Pick(BookQuery query, IEnumerable<BookMetadata> candidates)
    {
        var matches = candidates
            .Select(book => (Book: book, Title: CatalogNames.Match(query.Title, book.Title, book.Subtitle)))
            .Where(match => match.Title != TitleMatch.None && PeopleAgree(query, match.Book))
            .ToList();
        if (matches.Count == 0) return null;

        var bestTitle = matches.Max(match => match.Title);
        var best = matches.Where(match => match.Title == bestTitle).Select(match => match.Book).ToList();
        if (bestTitle == TitleMatch.MainTitle && best.Select(book => CatalogNames.Key(book.Title)).Distinct().Count() > 1) return null;
        if (string.IsNullOrWhiteSpace(query.Author) && !IsCertainWithoutAuthor(query, best)) return null;

        return best
            .OrderBy(book => DurationGap(query, book))
            .ThenByDescending(book => book.RatingCount ?? 0)
            .ThenBy(book => YearGap(query, book))
            .First();
    }

    public static bool Agrees(BookQuery query, BookMetadata book)
    {
        var hasTitle = !string.IsNullOrWhiteSpace(query.Title);
        var hasAuthor = !string.IsNullOrWhiteSpace(query.Author);
        if (!hasTitle && !hasAuthor) return true;
        if (hasTitle && CatalogNames.Match(query.Title, book.Title, book.Subtitle) != TitleMatch.None) return true;
        return hasAuthor && CatalogNames.AnyPersonMatches(query.Author!, book.Authors.Select(a => a.Name));
    }

    public static bool TitlesAgree(BookQuery query, BookMetadata book) =>
        string.IsNullOrWhiteSpace(query.Title) || CatalogNames.Match(query.Title, book.Title, book.Subtitle) != TitleMatch.None;

    private static bool PeopleAgree(BookQuery query, BookMetadata book)
    {
        if (!string.IsNullOrWhiteSpace(query.Author) && !CatalogNames.AnyPersonMatches(query.Author, book.Authors.Select(a => a.Name))) return false;
        return string.IsNullOrWhiteSpace(query.Narrator)
            || book.Narrators.Count == 0
            || CatalogNames.AnyPersonMatches(query.Narrator, book.Narrators.Select(n => n.Name));
    }

    private static bool IsCertainWithoutAuthor(BookQuery query, List<BookMetadata> best) =>
        query.Year != null
        && best.All(book => YearGap(query, book) <= 1)
        && best.Select(book => CatalogNames.Key(book.Authors.FirstOrDefault()?.Name)).Distinct().Count() == 1;

    private static double DurationGap(BookQuery query, BookMetadata book)
    {
        if (query.Duration is not { } wanted || wanted <= TimeSpan.Zero) return 0;
        if (book.Duration is not { } length) return 1;
        return Math.Round(Math.Min(1, Math.Abs((length - wanted).TotalMinutes) / wanted.TotalMinutes), 2);
    }

    private static int YearGap(BookQuery query, BookMetadata book)
    {
        if (query.Year is not { } wanted) return 0;
        var years = new[] { book.PublishedYear, book.FirstPublishedYear }.OfType<int>().ToList();
        return years.Count == 0 ? int.MaxValue : years.Min(year => Math.Abs(year - wanted));
    }
}

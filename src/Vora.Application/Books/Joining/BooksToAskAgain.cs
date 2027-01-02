using Vora.Domain.Enums;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Application.Books.Joining;

public sealed record KnownBook(Guid Id, Guid LibraryId, string Author, BookFormat Format, Guid? WorkId);

public static class BooksToAskAgain
{
    public static IReadOnlyList<KnownBook> Find(IReadOnlyCollection<KnownBook> books)
    {
        var formats = FormatsOf(books);
        var wanted = new List<KnownBook>();
        foreach (var author in ByAuthor(books))
        {
            if (author.DistinctBy(b => b.Author.ToLowerInvariant()).Count() > 1) wanted.AddRange(author);
            else wanted.AddRange(WithoutOtherHalf(author, formats));
        }
        return wanted;
    }

    public static IReadOnlyList<KnownBook> WithoutOtherHalf(IReadOnlyCollection<KnownBook> books)
    {
        var formats = FormatsOf(books);
        return ByAuthor(books).SelectMany(author => WithoutOtherHalf(author, formats)).ToList();
    }

    private static List<KnownBook> WithoutOtherHalf(IEnumerable<KnownBook> author, Dictionary<Guid, int> formats)
    {
        var alone = author.Where(b => b.WorkId is not { } work || formats[work] == 1).ToList();
        return alone.DistinctBy(b => b.Format).Count() > 1 ? alone : [];
    }

    private static IEnumerable<IGrouping<string, KnownBook>> ByAuthor(IEnumerable<KnownBook> books) =>
        books.GroupBy(b => CatalogNames.FamilyKey(b.Author)).Where(author => author.Key.Length > 0);

    private static Dictionary<Guid, int> FormatsOf(IEnumerable<KnownBook> books) =>
        books.Where(b => b.WorkId != null).GroupBy(b => b.WorkId).ToDictionary(work => work.Key.GetValueOrDefault(), work => work.Select(b => b.Format).Distinct().Count());
}

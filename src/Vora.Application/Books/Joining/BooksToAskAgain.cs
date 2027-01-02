using Vora.Domain.Enums;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Application.Books.Joining;

public sealed record KnownBook(Guid Id, Guid LibraryId, string Author, BookFormat Format, Guid? WorkId);

public static class BooksToAskAgain
{
    public static IReadOnlyList<KnownBook> Find(IReadOnlyCollection<KnownBook> books)
    {
        var formats = books.Where(b => b.WorkId != null).GroupBy(b => b.WorkId).ToDictionary(work => work.Key.GetValueOrDefault(), work => work.Select(b => b.Format).Distinct().Count());
        var wanted = new List<KnownBook>();
        foreach (var author in books.GroupBy(b => CatalogNames.FamilyKey(b.Author)).Where(author => author.Key.Length > 0))
        {
            if (author.DistinctBy(b => b.Author.ToLowerInvariant()).Count() > 1)
            {
                wanted.AddRange(author);
                continue;
            }
            var alone = author.Where(b => b.WorkId is not { } work || formats[work] == 1).ToList();
            if (alone.DistinctBy(b => b.Format).Count() > 1) wanted.AddRange(alone);
        }
        return wanted;
    }
}

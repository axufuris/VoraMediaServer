using Vora.Plugins.Dtos;

namespace Vora.Application.Books.Joining;

public static class CatalogAuthors
{
    private const char Separator = '|';

    public static List<string> Stored(IEnumerable<BookPerson> authors) =>
        authors.Where(author => !string.IsNullOrWhiteSpace(author.Id)).Select(author => $"{author.Id}{Separator}{author.Name}").Distinct().ToList();

    public static IReadOnlyList<(Guid PersonId, string CatalogId)> Identify(IReadOnlyDictionary<Guid, string> names, IEnumerable<string> stored)
    {
        var authors = stored.Select(author => author.Split(Separator, 2)).Where(author => author.Length == 2).Select(author => new BookPerson(author[1], author[0])).ToList();
        return names
            .Select(name => (PersonId: name.Key, CatalogId: Find(name.Value, authors)?.Id))
            .Where(known => known.CatalogId != null)
            .GroupBy(known => known.CatalogId)
            .Where(known => known.Count() == 1)
            .Select(known => (known.Single().PersonId, known.Key ?? string.Empty))
            .ToList();
    }

    public static BookPerson? Find(string name, IReadOnlyCollection<BookPerson> authors)
    {
        if (authors.FirstOrDefault(author => BookNames.Key(author.Name) == BookNames.Key(name)) is { } exact) return exact;
        var fitting = authors.Where(author => BookNames.NamesFitTogether(author.Name, name)).ToList();
        return fitting.Count == 1 ? fitting[0] : null;
    }
}

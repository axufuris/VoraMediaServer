using Vora.Application.Books.ViewModels;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Books.Details;

public sealed record CreditedSource(string ProviderId, string? PageUrl, IReadOnlyList<string> TextSources);

public interface ICatalogCredits
{
    List<CatalogCreditVM> For(IEnumerable<CreditedSource> sources);
}

public sealed class CatalogCredits(IEnumerable<IBookMetadataProvider> books, IEnumerable<IComicMetadataProvider> comics) : ICatalogCredits
{
    public static List<string> Stored(IEnumerable<CatalogCredit> sources) => sources.Select(source => $"{source.Url} {source.Text}").Distinct().ToList();

    public List<CatalogCreditVM> For(IEnumerable<CreditedSource> sources)
    {
        var credits = books.Select(p => (p.Id, p.Credit)).Concat(comics.Select(p => (p.Id, Credit: (CatalogCredit?)p.Credit)))
            .Where(p => p.Credit != null)
            .ToDictionary(p => p.Id, p => p.Credit!);
        return sources
            .Where(source => credits.ContainsKey(source.ProviderId))
            .SelectMany(source => source.TextSources
                .Select(text => text.Split(' ', 2))
                .Where(text => text.Length == 2)
                .Select(text => (Text: text[1], Url: text[0]))
                .Prepend((credits[source.ProviderId].Text, Url: source.PageUrl ?? credits[source.ProviderId].Url)))
            .Distinct()
            .Select(credit => new CatalogCreditVM { Text = credit.Text, Url = credit.Url })
            .ToList();
    }
}

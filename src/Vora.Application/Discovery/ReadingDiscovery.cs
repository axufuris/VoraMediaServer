using Microsoft.Extensions.Logging;
using Vora.Application.Books;
using Vora.Application.Books.Import;
using Vora.Application.Discovery.ViewModels;
using Vora.Application.Libraries;
using Vora.Application.Media;
using Vora.Application.Requests;
using Vora.Domain.Entities.Requests;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using BookFormat = Vora.Domain.Enums.BookFormat;

namespace Vora.Application.Discovery;

public sealed record ServerTitle(Guid Id, string Title, string? Authors, int? Year, string? PosterUrl);

public sealed record SeriesTitle(Guid Id, string Name);

public interface IReadingDiscoveryRepository
{
    Task<List<SeriesTitle>> GetComicSeriesAsync(MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<ServerTitle>> GetPopularBooksAsync(BookFormat format, MediaAccessFilter access, int count, CancellationToken cancellationToken = default);
    Task<List<ServerTitle>> GetPopularComicsAsync(MediaAccessFilter access, int count, CancellationToken cancellationToken = default);
    Task<List<ServerTitle>> GetNextInSeriesAsync(Guid profileId, BookFormat format, MediaAccessFilter access, int count, CancellationToken cancellationToken = default);
    Task<List<string>> GetAuthorsReadAsync(Guid profileId, int books, CancellationToken cancellationToken = default);
}

public sealed record LocalCopy(Guid? MediaItemId, Guid? OtherEditionId, RequestStatus? RequestStatus);

public interface IReadingDiscovery
{
    string ProviderId { get; }
    string ProviderName { get; }
    Task<IReadOnlyList<string>> GetSectionsAsync();
    IReadOnlyList<DiscoveryRowDefinitionDto> GetRows(IReadOnlyCollection<string> sections);
    Task<List<DiscoveryItemVM>> GetRowItemsAsync(string rowId, Guid? profileId, MediaViewer viewer, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LocalCopy>> FindLocalAsync(IReadOnlyList<DiscoveryItemDto> items, MediaViewer viewer, CancellationToken cancellationToken = default);
}

public sealed class ReadingDiscovery(
    IReadingDiscoveryRepository repository,
    IReadingImportRepository shelf,
    IRequestRepository requests,
    ILibraryRepository libraries,
    ISpoilerGuard spoilers,
    IEnumerable<IDiscoveryProvider> providers,
    ILogger<ReadingDiscovery> logger) : IReadingDiscovery
{
    private const int RowSize = 24;
    private const int BooksLookedAt = 40;
    private const int AuthorsAsked = 5;
    private const int TitlesPerAuthor = 6;
    private const string Popular = "popular_";
    private const string NextInSeries = "next_in_series_";
    private const string MoreByAuthors = "more_by_authors_";

    public string ProviderId => "vora_reading";
    public string ProviderName => "This server";

    public async Task<IReadOnlyList<string>> GetSectionsAsync()
    {
        var kept = (await libraries.GetAllProjectedAsync(library => library.Type)).Select(type => type.ToString()).ToHashSet(StringComparer.Ordinal);
        return DiscoverySections.Reading.Where(kept.Contains).ToList();
    }

    public IReadOnlyList<DiscoveryRowDefinitionDto> GetRows(IReadOnlyCollection<string> sections)
    {
        var rows = new List<DiscoveryRowDefinitionDto>();
        foreach (var section in DiscoverySections.Reading.Where(sections.Contains))
        {
            if (section != DiscoverySections.Comic)
            {
                rows.Add(Row(NextInSeries, "Next in your series", section));
                rows.Add(Row(MoreByAuthors, "More by authors you read", section));
            }
            rows.Add(Row(Popular, "Popular on this server", section));
        }
        return rows;
    }

    public async Task<List<DiscoveryItemVM>> GetRowItemsAsync(string rowId, Guid? profileId, MediaViewer viewer, CancellationToken cancellationToken = default)
    {
        if (GetRows(DiscoverySections.Reading).FirstOrDefault(known => known.Id == rowId) is not { } row) return [];

        if (rowId.StartsWith(Popular, StringComparison.Ordinal))
        {
            if (row.Section == DiscoverySections.Comic) return Held(row.Section, await repository.GetPopularComicsAsync(viewer.Access, RowSize, cancellationToken));
            var books = await repository.GetPopularBooksAsync(FormatOf(row.Section), viewer.Access, RowSize, cancellationToken);
            var hidden = await spoilers.FindHiddenAsync(profileId, books.Select(book => book.Id).ToList(), cancellationToken);
            return Held(row.Section, books.Select(book => hidden.Contains(book.Id) ? book with { PosterUrl = null } : book));
        }

        if (profileId is not { } profile) return [];
        return rowId.StartsWith(NextInSeries, StringComparison.Ordinal)
            ? Held(row.Section, await repository.GetNextInSeriesAsync(profile, FormatOf(row.Section), viewer.Access, RowSize, cancellationToken))
            : await GetMoreByAuthorsAsync(row.Section, profile, viewer, cancellationToken);
    }

    public async Task<IReadOnlyList<LocalCopy>> FindLocalAsync(IReadOnlyList<DiscoveryItemDto> items, MediaViewer viewer, CancellationToken cancellationToken = default)
    {
        if (items.Count == 0) return [];

        var books = items.Any(item => RequestTypes.IsBook(item.Type)) ? new ShelfMatcher(await shelf.GetShelfAsync(viewer.Access, cancellationToken)) : null;
        var comics = items.Any(item => item.Type == DiscoverySections.Comic)
            ? (await repository.GetComicSeriesAsync(viewer.Access, cancellationToken)).Where(series => BookNames.TitleKey(series.Name).Length > 0).ToLookup(series => BookNames.TitleKey(series.Name), series => series.Id)
            : null;
        var asked = viewer.CanRequest && books != null
            ? (await requests.GetOpenRequestsAsync()).Select(request => (request.Status, Book: RequestedBook.Of(request))).Where(request => request.Book != null).ToList()
            : [];

        return items.Select(item =>
        {
            if (!RequestTypes.IsBook(item.Type)) return new LocalCopy(comics?[BookNames.TitleKey(item.Title)].Cast<Guid?>().FirstOrDefault(), null, null);

            var format = FormatOf(item.Type);
            var editions = books?.Find(new ExportedBook { Title = item.Title, Authors = item.Authors.Select(author => author.Name).ToList(), Format = format }) ?? [];
            var wanted = new BookOnShelf(Guid.Empty, format, item.Title, string.Join(", ", item.Authors.Select(author => author.Name)), null, item.ExternalId);
            var request = asked.FirstOrDefault(known => known.Book?.Is(wanted) == true);
            return new LocalCopy(
                editions.FirstOrDefault(edition => edition.Format == format)?.Id,
                editions.FirstOrDefault(edition => edition.Format != format)?.Id,
                request.Book == null ? null : request.Status);
        }).ToList();
    }

    private async Task<List<DiscoveryItemVM>> GetMoreByAuthorsAsync(string section, Guid profileId, MediaViewer viewer, CancellationToken cancellationToken)
    {
        var authors = (await repository.GetAuthorsReadAsync(profileId, BooksLookedAt, cancellationToken))
            .Select(names => BookNames.SplitPeople(names).FirstOrDefault())
            .OfType<string>()
            .DistinctBy(BookNames.Key)
            .Take(AuthorsAsked)
            .ToList();

        var found = new List<DiscoveryItemDto>();
        foreach (var provider in providers.Where(provider => provider.Sections.Contains(section)))
        {
            foreach (var author in authors)
            {
                try
                {
                    found.AddRange(await provider.GetByAuthorAsync(author, cancellationToken));
                }
                catch (HttpRequestException ex)
                {
                    logger.LogInformation("{Provider} could not list the books of an author: {Reason}", provider.Id, ex.Message);
                }
            }
        }
        return found
            .Zip(await FindLocalAsync(found, viewer, cancellationToken), DiscoveryItemVM.From)
            .Where(title => !title.InLibrary)
            .DistinctBy(title => (title.ProviderId, title.ExternalId))
            .GroupBy(title => BookNames.Key(title.Authors.FirstOrDefault()?.Name))
            .SelectMany(titles => titles.Take(TitlesPerAuthor))
            .Take(RowSize)
            .ToList();
    }

    private List<DiscoveryItemVM> Held(string section, IEnumerable<ServerTitle> titles) => titles.Select(title => new DiscoveryItemVM
    {
        ExternalId = title.Id.ToString(),
        ProviderId = ProviderId,
        Title = title.Title,
        Type = section,
        Year = title.Year,
        PosterUrl = title.PosterUrl,
        Authors = BookNames.SplitPeople(title.Authors).Select(name => new DiscoveryCreatorVM { Name = name }).ToList(),
        InLibrary = true,
        MediaItemId = title.Id
    }).ToList();

    private DiscoveryRowDefinitionDto Row(string kind, string name, string section) =>
        new() { Id = kind + section.ToLowerInvariant(), Name = name, ProviderId = ProviderId, Section = section, IsOnByDefault = true };

    private static BookFormat FormatOf(string section) => section == DiscoverySections.EBook ? BookFormat.EBook : BookFormat.Audiobook;
}

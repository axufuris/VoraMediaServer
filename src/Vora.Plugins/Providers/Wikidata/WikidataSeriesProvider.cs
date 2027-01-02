using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Plugins.Providers.Wikidata;

public sealed class WikidataSeriesProvider : IBookSeriesProvider, IBookWorkProvider, IPluginConnectionTest
{
    public const string PluginId = "wikidata_series";
    public const string HttpClientName = "Wikidata";
    public const string BaseUrl = "https://www.wikidata.org/";
    public static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(5);
    private const string Language = "en";
    private const string AnyLanguage = "mul";
    private const int MostIds = 50;
    private const string InstanceOf = "P31";
    private const string Author = "P50";
    private const string OpenLibraryId = "P648";
    private const string FollowedBy = "P156";
    private const string HasPart = "P527";
    private const string Ordinal = "P1545";
    private static readonly string[] SeriesKinds = ["series", "trilogy", "duology", "tetralogy", "pentalogy", "hexalogy", "heptalogy", "cycle", "saga"];
    private static readonly string[] OtherMedia = ["film", "television", "comic", "comics", "manga", "anime", "game", "album"];
    private static readonly HashSet<string> SeriesWords = ["series", "trilogy", "duology", "tetralogy", "quartet", "quintet", "cycle", "saga", "sequence", "books", "novels"];
    private static readonly CatalogGate SharedGate = new(new CatalogGateOptions(TimeSpan.FromMilliseconds(500)) { LongestWait = LongestWait });

    private readonly CatalogClient _client;

    private sealed record Item(string Id, IReadOnlyList<string> Names, JsonElement Json);

    public string Id => PluginId;
    public string Name => "Wikidata";
    public string Version => "1.0.0";
    public string Description => "Knows which book series follows another, so Vora can offer the next series after the last book of one, and which books were published under two titles, so an ebook and its audiobook find each other. Asks Wikidata by the title or the series' name and the author, and sends the contact below. No account or key.";
    public bool IsSystemPlugin => true;
    public string Type => "BookSeries";
    public string DeveloperName => "Andy Xufuris";
    public string DocumentationUrl => "https://www.wikidata.org";
    public IEnumerable<LibraryKind> SupportedLibraryKinds => [LibraryKind.EBook, LibraryKind.Audiobook];

    public WikidataSeriesProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, ILogger<WikidataSeriesProvider> logger)
        : this(httpClientFactory, scopeFactory, logger, SharedGate)
    {
    }

    internal WikidataSeriesProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, ILogger<WikidataSeriesProvider> logger, CatalogGate gate)
    {
        _client = new CatalogClient(PluginId, Name, HttpClientName, httpClientFactory, scopeFactory, logger, gate);
    }

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => [WikimediaContact.Setting(Name)];

    public Task<PluginConnectionTestResult> TestConnectionAsync(IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken = default) =>
        _client.TestWithContactAsync(new CatalogRequest(SearchAddress("The Lord of the Rings"), HttpClientName), settings, cancellationToken);

    public async Task<CatalogAnswer<BookSeriesFacts>> FindSeriesAsync(string name, string author, CancellationToken cancellationToken = default)
    {
        var wanted = SeriesKey(name);
        if (wanted.Length == 0 || string.IsNullOrWhiteSpace(author)) return CatalogAnswer<BookSeriesFacts>.NotFound();

        var found = await AskAsync(SearchAddress(name), cancellationToken);
        if (found.Value == null) return found.Without<CatalogJson, BookSeriesFacts>();
        var ids = found.Value.Root.Items("search").Select(hit => hit.Text("id")).OfType<string>().ToList();
        if (ids.Count == 0) return CatalogAnswer<BookSeriesFacts>.NotFound();

        var (items, missed) = await GetItemsAsync(ids, "labels|aliases|claims", cancellationToken);
        if (items == null) return missed;
        var candidates = items.Where(item => item.Names.Any(known => SeriesKey(known) == wanted) && Linked(item, Author).Any()).ToList();
        if (candidates.Count == 0) return CatalogAnswer<BookSeriesFacts>.NotFound();

        var around = candidates.SelectMany(item => Linked(item, InstanceOf).Concat(Linked(item, Author)).Concat(Linked(item, FollowedBy))).Distinct().Take(MostIds).ToList();
        var (linked, unanswered) = await GetItemsAsync(around, "labels|aliases", cancellationToken);
        if (linked == null) return unanswered;
        var names = linked.ToDictionary(item => item.Id);

        var series = candidates
            .Where(item => IsBookSeries(Linked(item, InstanceOf).Select(NameOf)) && CatalogNames.AnyPersonMatches(author, Linked(item, Author).Select(NameOf).OfType<string>()))
            .Select(item => new BookSeriesFacts(CountBooks(item), Linked(item, FollowedBy).Select(names.GetValueOrDefault).OfType<Item>().Where(next => next.Names.Count > 0).Select(Next).FirstOrDefault()))
            .OrderByDescending(facts => facts.Next != null)
            .FirstOrDefault();
        return series == null ? CatalogAnswer<BookSeriesFacts>.NotFound() : CatalogAnswer<BookSeriesFacts>.Found(series);

        string? NameOf(string id) => names.GetValueOrDefault(id)?.Names.FirstOrDefault();
    }

    public async Task<CatalogAnswer<BookWorkFacts>> FindWorkAsync(string title, string author, CancellationToken cancellationToken = default)
    {
        var wanted = CatalogNames.Key(title);
        if (wanted.Length == 0 || string.IsNullOrWhiteSpace(author)) return CatalogAnswer<BookWorkFacts>.NotFound();

        var found = await AskAsync(SearchAddress(title), cancellationToken);
        if (found.Value == null) return found.Without<CatalogJson, BookWorkFacts>();
        var ids = found.Value.Root.Items("search").Select(hit => hit.Text("id")).OfType<string>().ToList();
        if (ids.Count == 0) return CatalogAnswer<BookWorkFacts>.NotFound();

        var (items, missed) = await GetItemsAsync(ids, "labels|aliases|claims", cancellationToken);
        if (items == null) return missed.Without<BookSeriesFacts, BookWorkFacts>();
        var works = items.Where(item => item.Names.Any(name => CatalogNames.Key(name) == wanted) && OpenLibraryIds(item).Any() && Linked(item, Author).Any()).ToList();
        if (works.Count == 0) return CatalogAnswer<BookWorkFacts>.NotFound();

        var (people, unanswered) = await GetItemsAsync(works.SelectMany(work => Linked(work, Author)).Distinct().Take(MostIds).ToList(), "labels|aliases", cancellationToken);
        if (people == null) return unanswered.Without<BookSeriesFacts, BookWorkFacts>();
        var names = people.ToDictionary(person => person.Id, person => person.Names);
        var written = works.Where(work => CatalogNames.AnyPersonMatches(author, Linked(work, Author).SelectMany(id => names.GetValueOrDefault(id) ?? []))).ToList();
        if (written.Count > 1) written = written.Where(work => OpenLibraryIds(work).Any(id => id.EndsWith('W'))).ToList();
        return written.Count == 1 ? CatalogAnswer<BookWorkFacts>.Found(new BookWorkFacts(written[0].Id)) : CatalogAnswer<BookWorkFacts>.NotFound();
    }

    private static IEnumerable<string> OpenLibraryIds(Item item) =>
        Statements(item, OpenLibraryId).Select(statement => statement.Child("mainsnak")?.Child("datavalue")?.Text("value")).OfType<string>();

    private async Task<CatalogAnswer<CatalogJson>> AskAsync(string address, CancellationToken cancellationToken) =>
        await _client.GetAsync(await _client.WithContactAsync(new CatalogRequest(address, HttpClientName)), cancellationToken);

    private async Task<(List<Item>? Items, CatalogAnswer<BookSeriesFacts> Missed)> GetItemsAsync(IReadOnlyCollection<string> ids, string props, CancellationToken cancellationToken)
    {
        var address = $"{BaseUrl}w/api.php?action=wbgetentities&format=json&languages={Language}%7C{AnyLanguage}&props={Uri.EscapeDataString(props)}&ids={Uri.EscapeDataString(string.Join('|', ids))}";
        var answer = await AskAsync(address, cancellationToken);
        if (answer.Value?.Root.Child("entities") is not { ValueKind: JsonValueKind.Object } entities) return (null, answer.Without<CatalogJson, BookSeriesFacts>());

        var items = entities.EnumerateObject().ToDictionary(entity => entity.Name, entity => new Item(entity.Name, NamesOf(entity.Value), entity.Value));
        return (ids.Select(items.GetValueOrDefault).OfType<Item>().ToList(), CatalogAnswer<BookSeriesFacts>.NotFound());
    }

    private static List<string> NamesOf(JsonElement entity)
    {
        string[] languages = [Language, AnyLanguage];
        var labels = languages.Select(language => entity.Child("labels")?.Child(language)?.Text("value")).OfType<string>().ToList();
        if (labels.Count == 0) return [];
        return labels.Concat(languages.SelectMany(language => entity.Child("aliases")?.Items(language).Select(alias => alias.Text("value")).OfType<string>() ?? [])).Distinct().ToList();
    }

    private static IEnumerable<string> Linked(Item item, string property) =>
        Statements(item, property).Select(statement => statement.Child("mainsnak")?.Child("datavalue")?.Child("value")?.Text("id")).OfType<string>();

    private static IEnumerable<JsonElement> Statements(Item item, string property)
    {
        var statements = item.Json.Child("claims")?.Items(property).Where(statement => statement.Text("rank") != "deprecated").ToList() ?? [];
        return statements.Exists(statement => statement.Text("rank") == "preferred") ? statements.Where(statement => statement.Text("rank") == "preferred") : statements;
    }

    private static int? CountBooks(Item item) =>
        Statements(item, HasPart)
            .SelectMany(part => part.Child("qualifiers")?.Items(Ordinal) ?? [])
            .Select(qualifier => int.TryParse(qualifier.Child("datavalue")?.Text("value"), out var number) ? number : (int?)null)
            .Max();

    private static bool IsBookSeries(IEnumerable<string?> kinds)
    {
        var words = kinds.OfType<string>().Select(kind => CatalogNames.Key(kind).Split(' ')).ToList();
        return words.Exists(kind => kind.Any(SeriesKinds.Contains) && !kind.Any(OtherMedia.Contains));
    }

    private static NextBookSeries Next(Item item) =>
        new(item.Names[0], item.Names.Skip(1).Concat(item.Names.Select(WithoutSeriesWord).OfType<string>()).Distinct().ToList(), $"{BaseUrl}wiki/{item.Id}");

    private static string? WithoutSeriesWord(string name)
    {
        var end = name.LastIndexOf(' ');
        return end > 0 && SeriesWords.Contains(name[(end + 1)..].ToLowerInvariant()) ? name[..end] : null;
    }

    private static string SeriesKey(string name) => CatalogNames.Key(WithoutSeriesWord(name.Trim()) ?? name);

    private static string SearchAddress(string name) =>
        $"{BaseUrl}w/api.php?action=wbsearchentities&format=json&language={Language}&uselang={Language}&type=item&limit=10&search={Uri.EscapeDataString(name.Trim())}";
}

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Plugins.Providers.LibriVox;

public sealed partial class LibriVoxDiscoveryProvider : IDiscoveryProvider
{
    public const string PluginId = "librivox_discovery";
    public const string HttpClientName = "LibriVox";
    private const string BaseUrl = "https://archive.org/";
    private const int PageSize = 24;
    private const int SearchSize = 20;
    private const int AuthorWorks = 40;
    private const int LongestQuery = 200;
    private const string Source = "LibriVox";
    private const string ListFields = "identifier,title,creator";
    private const string MostPlayed = "downloads desc";
    private const string Newest = "publicdate desc";
    private static readonly CatalogGate SharedGate = new(new CatalogGateOptions(TimeSpan.FromMilliseconds(500)));
    private static readonly string[] NotGenres = ["librivox", "audiobook", "audiobooks", "audio book", "audio books", "literature"];

    private static readonly (string Row, string Name, string? Subject, string Sort)[] Rows =
    [
        ("librivox_popular", "Free classics", null, MostPlayed),
        ("librivox_new", "New free recordings", null, Newest),
        ("librivox_mystery", "Free mysteries", "mystery", MostPlayed),
        ("librivox_science_fiction", "Free science fiction", "\"science fiction\"", MostPlayed),
        ("librivox_children", "Free children's audiobooks", "children", MostPlayed)
    ];

    private readonly CatalogClient _client;
    private readonly CatalogShelf _shelf;
    private readonly IServiceScopeFactory _scopeFactory;

    public string Id => PluginId;
    public string Name => "LibriVox Discover";
    public string ProviderName => Source;
    public string Version => "1.0.0";
    public string Description => "Free public domain audiobooks read by volunteers, for the Audiobooks tab of Discover, listed by the Internet Archive. No account or key.";
    public bool IsSystemPlugin => true;
    public string Type => "Discovery";
    public string DeveloperName => "Andy Xufuris";
    public string DocumentationUrl => "https://librivox.org";
    public IReadOnlyList<string> Sections { get; } = [DiscoverySections.Audiobook];

    public LibriVoxDiscoveryProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, IMemoryCache cache, ILogger<LibriVoxDiscoveryProvider> logger)
        : this(httpClientFactory, scopeFactory, cache, logger, SharedGate)
    {
    }

    internal LibriVoxDiscoveryProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, IMemoryCache cache, ILogger<LibriVoxDiscoveryProvider> logger, CatalogGate gate)
    {
        _client = new CatalogClient(PluginId, Source, HttpClientName, httpClientFactory, scopeFactory, logger, gate);
        _shelf = new CatalogShelf(PluginId, Source, cache);
        _scopeFactory = scopeFactory;
    }

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => [];

    public Task<bool> IsConfiguredAsync(CancellationToken cancellationToken = default) => _client.IsSwitchedOnAsync();

    public async Task<IEnumerable<DiscoveryRowDefinitionDto>> GetAvailableRowsAsync(CancellationToken cancellationToken = default) =>
        await _client.IsSwitchedOnAsync()
            ? Rows.Select(row => new DiscoveryRowDefinitionDto { Id = row.Row, Name = row.Name, ProviderId = Id, Section = DiscoverySections.Audiobook, IsOnByDefault = true })
            : [];

    public async Task<IEnumerable<DiscoveryItemDto>> GetRowItemsAsync(string rowId, int page = 1, CancellationToken cancellationToken = default)
    {
        if (Rows.FirstOrDefault(row => row.Row == rowId) is not { Row: not null } row) return [];
        var language = await LanguageAsync();
        var filter = row.Subject == null ? language : $"{language} AND subject:({row.Subject})";
        return OneOfEach(await ListAsync($"row:{rowId}:{page}:{language}", filter, row.Sort, PageSize, page, cancellationToken));
    }

    public async Task<DiscoveryItemDetailsDto?> GetItemDetailsAsync(string externalId, string type, CancellationToken cancellationToken = default)
    {
        if (!Sections.Contains(type) || !RecordingId().IsMatch(externalId)) return null;
        return await _shelf.GetAsync($"book:{externalId}", async () =>
        {
            var answer = await _client.GetAsync(new CatalogRequest($"{BaseUrl}metadata/{externalId}", "archive"), cancellationToken);
            return answer.Map(json => ReadRecording(externalId, json.Root));
        }, cancellationToken);
    }

    public async Task<DiscoveryActorDto?> GetActorDetailsAsync(string externalId, CancellationToken cancellationToken = default)
    {
        var books = (await GetByAuthorAsync(externalId, cancellationToken)).ToList();
        return books.Count == 0 ? null : new DiscoveryActorDto { ExternalId = externalId, ProviderId = Id, Name = externalId, Filmography = books };
    }

    public async Task<IEnumerable<DiscoveryItemDto>> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        var words = CatalogNames.SearchWords(query);
        if (words.Length is 0 or > LongestQuery) return [];
        var every = string.Join(" AND ", words.Split(' ').Select(word => $"(title:({word}) OR creator:({word}))"));
        return await ListAsync($"search:{words}", every, MostPlayed, SearchSize, 1, cancellationToken);
    }

    public async Task<IEnumerable<DiscoveryItemDto>> GetByAuthorAsync(string author, CancellationToken cancellationToken = default)
    {
        var words = CatalogNames.SearchWords(author);
        if (words.Length is 0 or > LongestQuery) return [];
        return OneOfEach(await ListAsync($"by:{words}", $"creator:(\"{words}\")", MostPlayed, AuthorWorks, 1, cancellationToken));
    }

    private async Task<IReadOnlyList<DiscoveryItemDto>> ListAsync(string key, string filter, string sort, int limit, int page, CancellationToken cancellationToken)
    {
        var query = $"collection:librivoxaudio AND mediatype:audio AND NOT identifier:*poem* AND {filter}";
        var address = $"{BaseUrl}advancedsearch.php?q={Uri.EscapeDataString(query)}&fl[]={ListFields}&sort[]={Uri.EscapeDataString(sort)}&rows={limit}&page={page}&output=json";
        return await _shelf.GetAsync<IReadOnlyList<DiscoveryItemDto>>(key, async () =>
        {
            var answer = await _client.GetAsync(new CatalogRequest(address, "archive"), cancellationToken);
            return answer.Map(json => (json.Root.Child("response") is { } response ? response.Items("docs") : [])
                .Select(Item)
                .OfType<DiscoveryItemDto>()
                .ToList() as IReadOnlyList<DiscoveryItemDto>);
        }, cancellationToken) ?? [];
    }

    private static IEnumerable<DiscoveryItemDto> OneOfEach(IEnumerable<DiscoveryItemDto> recordings) =>
        recordings.DistinctBy(recording => (CatalogNames.SearchWords(recording.Title), recording.Authors.FirstOrDefault()?.Name));

    private DiscoveryItemDto? Item(JsonElement recording)
    {
        if (recording.Text("identifier") is not { } id || !RecordingId().IsMatch(id) || recording.Text("title") is not { } title) return null;
        return new DiscoveryItemDto
        {
            ExternalId = id,
            ProviderId = Id,
            Type = DiscoverySections.Audiobook,
            Title = CleanTitle(title, Creators(recording)),
            PosterUrl = $"{BaseUrl}services/img/{id}",
            Authors = Creators(recording)
        };
    }

    private DiscoveryItemDetailsDto? ReadRecording(string id, JsonElement record)
    {
        if (record.Child("metadata") is not { } metadata || metadata.Text("title") is not { } title) return null;
        if (!Values(metadata, "collection").Contains("librivoxaudio")) return null;

        var cover = record.Items("files").FirstOrDefault(file => file.Text("format") == "JPEG").Text("name");
        return new DiscoveryItemDetailsDto
        {
            ExternalId = id,
            ProviderId = Id,
            Type = DiscoverySections.Audiobook,
            Title = CleanTitle(title, Creators(metadata)),
            PosterUrl = cover == null ? $"{BaseUrl}services/img/{id}" : $"{BaseUrl}download/{id}/{Uri.EscapeDataString(cover)}",
            Authors = Creators(metadata),
            Overview = Blurb(metadata),
            RuntimeMinutes = Minutes(metadata.Text("runtime")),
            Genres = Values(metadata, "subject")
                .Select(subject => subject.Trim())
                .Where(subject => subject.Length > 0 && !NotGenres.Contains(subject, StringComparer.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(6)
                .ToList(),
            SourceName = Source,
            SourceUrl = $"{BaseUrl}details/{id}"
        };
    }

    private async Task<string> LanguageAsync()
    {
        using var scope = _scopeFactory.CreateScope();
        var language = await scope.ServiceProvider.GetRequiredService<IPluginSettingsProvider>().GetMetadataLanguageAsync();
        return MetadataLanguageCodes.EnglishName(language) is { } name ? $"language:({language} OR {name})" : $"language:({language})";
    }

    private static List<DiscoveryCreatorDto> Creators(JsonElement recording) =>
        Values(recording, "creator").Where(name => name.Trim().Length > 0).Select(name => new DiscoveryCreatorDto(name.Trim(), name.Trim())).ToList();

    private static List<string> Values(JsonElement record, string name) => record.Child(name) switch
    {
        { ValueKind: JsonValueKind.Array } many => many.EnumerateArray().Select(value => value.AsText()).OfType<string>().ToList(),
        { } one when one.AsText() is { } text => [.. text.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)],
        _ => []
    };

    private static string? Blurb(JsonElement metadata)
    {
        var text = CatalogText.FromHtml(string.Join("\n\n", metadata.Child("description") is { ValueKind: JsonValueKind.Array } ? metadata.Texts("description") : [metadata.Text("description") ?? string.Empty]));
        if (text == null) return null;
        var end = Closing().Match(text);
        return CatalogText.Tidy(end.Success ? text[..end.Index] : text);
    }

    private static string CleanTitle(string title, IEnumerable<DiscoveryCreatorDto> creators)
    {
        var clean = TitleNote().Replace(title, string.Empty).Trim();
        var byline = creators
            .SelectMany(creator => new[] { $", by {creator.Name}", $" by {creator.Name}" })
            .FirstOrDefault(ending => clean.EndsWith(ending, StringComparison.OrdinalIgnoreCase));
        if (byline != null) clean = clean[..^byline.Length].Trim();
        return clean.Length > 0 ? clean : title;
    }

    private static int? Minutes(string? runtime)
    {
        if (runtime == null) return null;
        var parts = runtime.Split(':', '.');
        if (parts.Length is < 2 or > 3 || parts.Any(part => !int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out _))) return null;
        var numbers = parts.Select(part => int.Parse(part, CultureInfo.InvariantCulture)).ToList();
        var minutes = numbers.Count == 3 ? numbers[0] * 60L + numbers[1] : numbers[0];
        return minutes is > 0 and < 100_000 ? (int)minutes : null;
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z")]
    private static partial Regex RecordingId();

    [GeneratedRegex(@"\s*\((version|dramatic reading)[^)]*\)\s*\z", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex TitleNote();

    [GeneratedRegex(@"For (further|more) (information|free audio ?books)", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex Closing();
}

using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Plugins.Providers.MusicBrainz;

public class MusicBrainzMetadataProvider : IArtistInfoProvider, IMusicBrainzArtistSearch
{
    public const string PluginId = "musicbrainz_metadata";
    public const string WikimediaHttpClientName = "WikimediaHttpClient";
    public const string WikipediaSource = "Wikipedia";
    public const int MaxTags = 10;
    public const int MinimumFolksonomyTagCount = 2;

    private const string ArtistSearchUrlTemplate = "https://musicbrainz.org/ws/2/artist/?query={0}&fmt=json&limit=10";
    private const string ArtistLookupUrlTemplate = "https://musicbrainz.org/ws/2/artist/{0}?inc=genres+tags+url-rels&fmt=json";
    private const string WikidataSitelinksUrlTemplate = "https://www.wikidata.org/w/api.php?action=wbgetentities&ids={0}&props=sitelinks&sitefilter={1}&format=json";
    private const string WikipediaSummaryUrlTemplate = "https://{0}.wikipedia.org/api/rest_v1/page/summary/{1}";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<MusicBrainzMetadataProvider> _logger;

    public string Id => PluginId;
    public string Name => "MusicBrainz Artist Info";
    public string ProviderName => "MusicBrainz";
    public string Version => "1.0.0";
    public string Description => "Artist genres and tags from MusicBrainz, and a short biography from Wikipedia in the server's metadata language (English when there is none). Finds each artist's MusicBrainz id, which ListenBrainz needs. Open data, no API key; Vora asks each site at most once a second.";
    public bool IsSystemPlugin => true;
    public string Type => "MusicMetadata";
    public string DeveloperName => "Andy Xufuris";
    public IEnumerable<LibraryKind> SupportedLibraryKinds => new[] { LibraryKind.Music };

    public MusicBrainzMetadataProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, ILogger<MusicBrainzMetadataProvider> logger)
    {
        _httpClientFactory = httpClientFactory;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => Array.Empty<PluginSettingDefinitionDto>();

    public async Task<MusicBrainzArtistSearchResult> SearchArtistsAsync(string name, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name)) return new MusicBrainzArtistSearchResult { Answered = true };

        var query = $"artist:\"{EscapeLucene(name.Trim())}\"";
        var url = string.Format(ArtistSearchUrlTemplate, Uri.EscapeDataString(query));
        try
        {
            using var response = await MusicBrainz().GetAsync(url, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogDebug("MusicBrainz artist search answered {Status} for {Artist}", (int)response.StatusCode, name);
                return MusicBrainzArtistSearchResult.NoAnswer;
            }
            return ReadArtistSearch(await response.Content.ReadAsStringAsync(cancellationToken));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug(ex, "MusicBrainz artist search failed for {Artist}", name);
            return MusicBrainzArtistSearchResult.NoAnswer;
        }
    }

    internal static MusicBrainzArtistSearchResult ReadArtistSearch(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("artists", out var artists) || artists.ValueKind != JsonValueKind.Array)
            {
                return MusicBrainzArtistSearchResult.NoAnswer;
            }

            var candidates = new List<MusicBrainzArtistCandidate>();
            foreach (var artist in artists.EnumerateArray())
            {
                var id = ReadString(artist, "id");
                var name = ReadString(artist, "name");
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name)) continue;
                var score = artist.TryGetProperty("score", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out var n) ? n : 0;
                candidates.Add(new MusicBrainzArtistCandidate(id, name, score));
            }
            return new MusicBrainzArtistSearchResult { Answered = true, Candidates = candidates };
        }
        catch (JsonException)
        {
            return MusicBrainzArtistSearchResult.NoAnswer;
        }
    }

    public async Task<ArtistInfo> GetArtistInfoAsync(ArtistQuery artist, bool includeBiography, CancellationToken cancellationToken)
    {
        if (artist.MusicBrainzId is not { } raw || !Guid.TryParse(raw, out var mbid)) return ArtistInfo.NotFound;

        string json;
        try
        {
            using var response = await MusicBrainz().GetAsync(string.Format(ArtistLookupUrlTemplate, mbid.ToString("D")), cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound) return ArtistInfo.NotFound;
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogDebug("MusicBrainz artist lookup answered {Status} for {Mbid}", (int)response.StatusCode, mbid);
                return ArtistInfo.Unavailable;
            }
            json = await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug(ex, "MusicBrainz artist lookup failed for {Mbid}", mbid);
            return ArtistInfo.Unavailable;
        }

        var details = ReadArtistDetails(json);
        if (details == null) return ArtistInfo.Unavailable;

        string? biography = null;
        if (includeBiography)
        {
            biography = await ReadBiographyAsync(details, cancellationToken);
        }

        return new ArtistInfo
        {
            Outcome = PopularityLookupOutcome.Found,
            Tags = details.Tags,
            Biography = biography,
            BiographySource = biography == null ? null : WikipediaSource,
        };
    }

    internal sealed record ArtistDetails(IReadOnlyList<string> Tags, string? WikidataId, string? WikipediaUrl);

    internal static ArtistDetails? ReadArtistDetails(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            var genres = ReadCounted(root, "genres");
            var tags = ReadCounted(root, "tags").Where(t => t.Count >= MinimumFolksonomyTagCount);
            var names = genres
                .OrderByDescending(g => g.Count)
                .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .Concat(tags.OrderByDescending(t => t.Count).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
                .Select(t => t.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxTags)
                .ToList();

            string? wikidata = null;
            string? wikipedia = null;
            if (root.TryGetProperty("relations", out var relations) && relations.ValueKind == JsonValueKind.Array)
            {
                foreach (var relation in relations.EnumerateArray())
                {
                    var type = ReadString(relation, "type");
                    var resource = relation.TryGetProperty("url", out var url) && url.ValueKind == JsonValueKind.Object ? ReadString(url, "resource") : null;
                    if (string.IsNullOrWhiteSpace(resource)) continue;
                    if (type == "wikidata") wikidata ??= WikidataIdFrom(resource);
                    if (type == "wikipedia") wikipedia ??= resource;
                }
            }

            return new ArtistDetails(names, wikidata, wikipedia);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static List<(string Name, int Count)> ReadCounted(JsonElement root, string property)
    {
        var list = new List<(string, int)>();
        if (!root.TryGetProperty(property, out var items) || items.ValueKind != JsonValueKind.Array) return list;
        foreach (var item in items.EnumerateArray())
        {
            var name = ReadString(item, "name")?.Trim();
            if (string.IsNullOrWhiteSpace(name)) continue;
            var count = item.TryGetProperty("count", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var n) ? n : 0;
            list.Add((name, count));
        }
        return list;
    }

    internal static string? WikidataIdFrom(string resource)
    {
        var last = resource.TrimEnd('/').Split('/').LastOrDefault();
        return last != null && last.Length > 1 && (last[0] == 'Q' || last[0] == 'q') && last[1..].All(char.IsDigit) ? "Q" + last[1..] : null;
    }

    private async Task<string?> ReadBiographyAsync(ArtistDetails details, CancellationToken cancellationToken)
    {
        var language = await MetadataLanguageAsync();
        try
        {
            var page = details.WikidataId != null
                ? await WikipediaPageFromWikidataAsync(details.WikidataId, language, cancellationToken)
                : WikipediaPageFromUrl(details.WikipediaUrl);
            if (page == null) return null;

            using var response = await Wikimedia().GetAsync(
                string.Format(WikipediaSummaryUrlTemplate, page.Value.Language, Uri.EscapeDataString(page.Value.Title.Replace(' ', '_'))),
                cancellationToken);
            if (!response.IsSuccessStatusCode) return null;
            return ReadWikipediaExtract(await response.Content.ReadAsStringAsync(cancellationToken));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug(ex, "Wikipedia biography lookup failed for {Wikidata}", details.WikidataId);
            return null;
        }
    }

    private async Task<(string Language, string Title)?> WikipediaPageFromWikidataAsync(string wikidataId, string language, CancellationToken cancellationToken)
    {
        var sites = language == "en" ? "enwiki" : $"{language}wiki|enwiki";
        using var response = await Wikimedia().GetAsync(string.Format(WikidataSitelinksUrlTemplate, wikidataId, Uri.EscapeDataString(sites)), cancellationToken);
        if (!response.IsSuccessStatusCode) return null;
        return PickSitelink(await response.Content.ReadAsStringAsync(cancellationToken), wikidataId, language);
    }

    internal static (string Language, string Title)? PickSitelink(string json, string wikidataId, string language)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("entities", out var entities)
                || !entities.TryGetProperty(wikidataId, out var entity)
                || !entity.TryGetProperty("sitelinks", out var sitelinks)
                || sitelinks.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (var lang in language == "en" ? new[] { "en" } : new[] { language, "en" })
            {
                if (sitelinks.TryGetProperty($"{lang}wiki", out var link) && ReadString(link, "title") is { Length: > 0 } title)
                {
                    return (lang, title);
                }
            }
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static (string Language, string Title)? WikipediaPageFromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        var host = uri.Host.Split('.');
        if (host.Length < 3 || !uri.Host.EndsWith(".wikipedia.org", StringComparison.OrdinalIgnoreCase)) return null;
        var path = uri.AbsolutePath;
        const string prefix = "/wiki/";
        if (!path.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var title = Uri.UnescapeDataString(path[prefix.Length..]).Replace('_', ' ');
        return title.Length == 0 ? null : (host[0].ToLowerInvariant(), title);
    }

    internal static string? ReadWikipediaExtract(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (ReadString(root, "type") != "standard") return null;
            var extract = ReadString(root, "extract")?.Replace("\r\n", "\n").Trim();
            return string.IsNullOrWhiteSpace(extract) ? null : extract;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<string> MetadataLanguageAsync()
    {
        using var scope = _scopeFactory.CreateScope();
        var settings = scope.ServiceProvider.GetService<IPluginSettingsProvider>();
        var code = settings == null ? null : await settings.GetMetadataLanguageAsync();
        return MetadataLanguageCodes.ToIso6391(code);
    }

    private HttpClient MusicBrainz() => _httpClientFactory.CreateClient(MusicBrainzArtworkProvider.HttpClientName);

    private HttpClient Wikimedia() => _httpClientFactory.CreateClient(WikimediaHttpClientName);

    private static string? ReadString(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    internal static string EscapeLucene(string input)
    {
        var sb = new StringBuilder(input.Length);
        foreach (var c in input)
        {
            if ("\\\":+-!(){}[]^~*?|&/".Contains(c)) sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }
}

using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.MusicBrainz;

namespace Vora.Application.Tests.Media;

public class MusicBrainzMetadataProviderTests
{
    private const string Radiohead = "a74b1b7f-71a5-4011-9441-d0b5e4122711";

    private const string NirvanaSearch = """
    {"created":"2026-12-12T00:59:53.385Z","count":43,"offset":0,"artists":[
        {"id":"5b11f4ce-a62d-471e-81fc-a69a8278c7da","type":"Group","score":100,"name":"Nirvana","sort-name":"Nirvana","country":"US","disambiguation":"1980s–1990s US grunge band"},
        {"id":"9282c8b4-ca0b-4c6b-b7e3-4f7762dfc4d6","type":"Group","score":75,"name":"Nirvana","sort-name":"Nirvana","disambiguation":"60s band from the UK"},
        {"id":"c3a64a25-251b-4d03-afba-1471440245b8","score":74,"name":"Approaching Nirvana"}]}
    """;

    private const string RadioheadLookup = """
    {"id":"a74b1b7f-71a5-4011-9441-d0b5e4122711","name":"Radiohead",
     "genres":[{"count":43,"name":"alternative rock","disambiguation":""},{"count":1,"name":"ambient pop"},{"count":3,"name":"art pop"},{"count":30,"name":"art rock"}],
     "tags":[{"count":2,"name":"alternative"},{"count":43,"name":"alternative rock"},{"count":2,"name":"british"},{"count":1,"name":"seen live"}],
     "relations":[{"type":"discogs","url":{"resource":"https://www.discogs.com/artist/3840"}},{"type":"wikidata","url":{"resource":"https://www.wikidata.org/wiki/Q44190"}}]}
    """;

    private const string Sitelinks = """
    {"entities":{"Q44190":{"type":"item","id":"Q44190","sitelinks":{
        "dewiki":{"site":"dewiki","title":"Radiohead","badges":[]},
        "enwiki":{"site":"enwiki","title":"Radiohead","badges":[]}}}},"success":1}
    """;

    private const string EnglishOnlySitelinks = """
    {"entities":{"Q1":{"id":"Q1","sitelinks":{"enwiki":{"site":"enwiki","title":"Some Band"}}}},"success":1}
    """;

    private const string WikipediaSummary = """
    {"type":"standard","title":"Radiohead","wikibase_item":"Q44190","lang":"en","extract":"Radiohead are an English rock band formed in Abingdon, Oxfordshire, in 1985."}
    """;

    private sealed class RouteHandler(Func<Uri, (HttpStatusCode Status, string Body)> route) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri ?? new Uri("http://invalid");
            Requests.Add(uri);
            var (status, body) = route(uri);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static (MusicBrainzMetadataProvider Provider, RouteHandler Handler) Provider(Func<Uri, (HttpStatusCode, string)> route, string language = "eng")
    {
        var handler = new RouteHandler(route);
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(handler));

        var settings = Substitute.For<IPluginSettingsProvider>();
        settings.GetMetadataLanguageAsync().Returns(language);
        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(IPluginSettingsProvider)).Returns(settings);
        var scope = Substitute.For<IServiceScope>();
        scope.ServiceProvider.Returns(services);
        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        scopeFactory.CreateScope().Returns(scope);

        return (new MusicBrainzMetadataProvider(factory, scopeFactory, NullLogger<MusicBrainzMetadataProvider>.Instance), handler);
    }

    private static (HttpStatusCode, string) Happy(Uri uri)
    {
        if (uri.Host == "musicbrainz.org") return (HttpStatusCode.OK, RadioheadLookup);
        if (uri.Host == "www.wikidata.org") return (HttpStatusCode.OK, Sitelinks);
        if (uri.Host.EndsWith(".wikipedia.org")) return (HttpStatusCode.OK, WikipediaSummary);
        return (HttpStatusCode.NotFound, "{}");
    }

    [Fact]
    public void Search_results_keep_every_candidate_with_its_score()
    {
        var result = MusicBrainzMetadataProvider.ReadArtistSearch(NirvanaSearch);

        result.Answered.Should().BeTrue();
        result.Candidates.Select(c => (c.Name, c.Score)).Should().Equal(("Nirvana", 100), ("Nirvana", 75), ("Approaching Nirvana", 74));
    }

    [Fact]
    public void A_busy_answer_is_no_answer_rather_than_no_match()
    {
        MusicBrainzMetadataProvider.ReadArtistSearch("""{"error": "The MusicBrainz web server is currently busy. Please try again later."}""")
            .Answered.Should().BeFalse();
    }

    [Fact]
    public async Task A_search_that_fails_is_no_answer()
    {
        var (provider, _) = Provider(_ => (HttpStatusCode.ServiceUnavailable, """{"error":"busy"}"""));

        (await provider.SearchArtistsAsync("Nirvana", TestContext.Current.CancellationToken)).Answered.Should().BeFalse();
    }

    [Fact]
    public async Task The_search_asks_for_the_quoted_escaped_name()
    {
        var (provider, handler) = Provider(_ => (HttpStatusCode.OK, NirvanaSearch));

        await provider.SearchArtistsAsync("AC/DC", TestContext.Current.CancellationToken);

        Uri.UnescapeDataString(handler.Requests.Single().Query).Should().Contain("query=artist:\"AC\\/DC\"");
    }

    [Fact]
    public void Genres_come_first_by_vote_then_well_supported_tags()
    {
        var details = MusicBrainzMetadataProvider.ReadArtistDetails(RadioheadLookup);

        details.Should().NotBeNull();
        details?.Tags.Should().Equal("alternative rock", "art rock", "art pop", "ambient pop", "alternative", "british");
        details?.WikidataId.Should().Be("Q44190");
    }

    [Fact]
    public async Task Tags_and_an_english_biography_come_from_musicbrainz_wikidata_and_wikipedia()
    {
        var (provider, handler) = Provider(Happy);

        var info = await provider.GetArtistInfoAsync(new ArtistQuery("Radiohead", Radiohead), includeBiography: true, TestContext.Current.CancellationToken);

        info.Outcome.Should().Be(PopularityLookupOutcome.Found);
        info.Tags.Should().Contain("alternative rock");
        info.Biography.Should().StartWith("Radiohead are an English rock band");
        info.BiographySource.Should().Be(MusicBrainzMetadataProvider.WikipediaSource);
        handler.Requests.Select(r => r.Host).Should().Equal("musicbrainz.org", "www.wikidata.org", "en.wikipedia.org");
        handler.Requests[0].AbsolutePath.Should().Be($"/ws/2/artist/{Radiohead}");
        handler.Requests[2].AbsolutePath.Should().Be("/api/rest_v1/page/summary/Radiohead");
    }

    [Fact]
    public async Task The_biography_is_in_the_servers_metadata_language_when_wikipedia_has_it()
    {
        var (provider, handler) = Provider(Happy, language: "deu");

        await provider.GetArtistInfoAsync(new ArtistQuery("Radiohead", Radiohead), includeBiography: true, TestContext.Current.CancellationToken);

        Uri.UnescapeDataString(handler.Requests[1].Query).Should().Contain("sitefilter=dewiki|enwiki");
        handler.Requests[2].Host.Should().Be("de.wikipedia.org");
    }

    [Fact]
    public void English_is_the_fallback_when_the_language_has_no_article()
    {
        MusicBrainzMetadataProvider.PickSitelink(EnglishOnlySitelinks, "Q1", "fr").Should().Be(("en", "Some Band"));
        MusicBrainzMetadataProvider.PickSitelink(Sitelinks, "Q44190", "de").Should().Be(("de", "Radiohead"));
        MusicBrainzMetadataProvider.PickSitelink("""{"entities":{"Q1":{"id":"Q1","sitelinks":{}}}}""", "Q1", "en").Should().BeNull();
    }

    [Fact]
    public async Task No_biography_is_fetched_when_the_artist_already_has_one()
    {
        var (provider, handler) = Provider(Happy);

        var info = await provider.GetArtistInfoAsync(new ArtistQuery("Radiohead", Radiohead), includeBiography: false, TestContext.Current.CancellationToken);

        info.Biography.Should().BeNull();
        info.BiographySource.Should().BeNull();
        handler.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task A_missing_wikipedia_page_still_returns_the_tags()
    {
        var (provider, _) = Provider(uri => uri.Host.EndsWith(".wikipedia.org") ? (HttpStatusCode.NotFound, """{"type":"https://mediawiki.org/wiki/HyperSwitch/errors/not_found"}""") : Happy(uri));

        var info = await provider.GetArtistInfoAsync(new ArtistQuery("Radiohead", Radiohead), includeBiography: true, TestContext.Current.CancellationToken);

        info.Outcome.Should().Be(PopularityLookupOutcome.Found);
        info.Tags.Should().NotBeEmpty();
        info.Biography.Should().BeNull();
    }

    [Fact]
    public async Task An_artist_without_a_musicbrainz_id_is_not_found_without_a_call()
    {
        var (provider, handler) = Provider(Happy);

        (await provider.GetArtistInfoAsync(new ArtistQuery("Radiohead", null), true, TestContext.Current.CancellationToken)).Outcome.Should().Be(PopularityLookupOutcome.NotFound);
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task A_busy_musicbrainz_is_unavailable()
    {
        var (provider, _) = Provider(_ => (HttpStatusCode.ServiceUnavailable, """{"error":"busy"}"""));

        (await provider.GetArtistInfoAsync(new ArtistQuery("Radiohead", Radiohead), true, TestContext.Current.CancellationToken)).Outcome.Should().Be(PopularityLookupOutcome.Unavailable);
    }

    [Theory]
    [InlineData("""{"type":"disambiguation","extract":"Nirvana may refer to:"}""", null)]
    [InlineData("""{"type":"standard","extract":"  "}""", null)]
    [InlineData("""{"type":"standard","extract":"A band.\r\nFrom Seattle."}""", "A band.\nFrom Seattle.")]
    public void Only_a_standard_article_extract_is_a_biography(string json, string? expected)
    {
        MusicBrainzMetadataProvider.ReadWikipediaExtract(json).Should().Be(expected);
    }

    [Theory]
    [InlineData("https://en.wikipedia.org/wiki/Sigur_R%C3%B3s", "en", "Sigur Rós")]
    [InlineData("https://de.wikipedia.org/wiki/Die_%C3%84rzte", "de", "Die Ärzte")]
    public void A_direct_wikipedia_link_names_the_language_and_page(string url, string language, string title)
    {
        MusicBrainzMetadataProvider.WikipediaPageFromUrl(url).Should().Be((language, title));
    }

    [Fact]
    public void The_plugin_needs_no_settings()
    {
        var (provider, _) = Provider(Happy);

        provider.GetSettingDefinitions().Should().BeEmpty();
    }
}

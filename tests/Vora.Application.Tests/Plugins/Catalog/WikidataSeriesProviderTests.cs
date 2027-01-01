using System.Net;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.Wikidata;

namespace Vora.Application.Tests.Plugins.Catalog;

public sealed class WikidataSeriesProviderTests
{
    private const string Found = """{"search":[{"id":"Q1"},{"id":"Q2"}]}""";

    private const string Candidates = """
        {"entities":{
          "Q1":{"labels":{"en":{"value":"The Harbour"}},"claims":{"P31":[{"rank":"normal","mainsnak":{"datavalue":{"value":{"id":"Q10"}}}}],"P50":[{"rank":"normal","mainsnak":{"datavalue":{"value":{"id":"Q20"}}}}],
                "P156":[{"rank":"normal","mainsnak":{"datavalue":{"value":{"id":"Q31"}}}}]}},
          "Q2":{"labels":{"en":{"value":"Harbour Trilogy"}},"aliases":{"en":[{"value":"Harbour"}]},
                "claims":{"P31":[{"rank":"normal","mainsnak":{"datavalue":{"value":{"id":"Q11"}}}}],"P50":[{"rank":"normal","mainsnak":{"datavalue":{"value":{"id":"Q20"}}}}],
                "P156":[{"rank":"deprecated","mainsnak":{"datavalue":{"value":{"id":"Q31"}}}},{"rank":"normal","mainsnak":{"datavalue":{"value":{"id":"Q30"}}}}],
                "P527":[{"rank":"normal","mainsnak":{},"qualifiers":{"P1545":[{"datavalue":{"value":"1"}}]}},{"rank":"normal","mainsnak":{},"qualifiers":{"P1545":[{"datavalue":{"value":"3"}}]}},{"rank":"normal","mainsnak":{}}]}}}}
        """;

    private const string Linked = """
        {"entities":{
          "Q10":{"labels":{"en":{"value":"film series"}}},
          "Q11":{"labels":{"en":{"value":"novel series"}}},
          "Q20":{"labels":{"en":{"value":"Ada Example"}}},
          "Q30":{"labels":{"en":{"value":"Lantern Trilogy"}},"aliases":{"en":[{"value":"The Lanterns"}]}},
          "Q31":{"labels":{"en":{"value":"Wrong One"}}}}}
        """;

    private readonly CatalogTestHost _host = new();
    private readonly WikidataSeriesProvider _provider;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public WikidataSeriesProviderTests()
    {
        _provider = new WikidataSeriesProvider(_host, _host, _host.Logger<WikidataSeriesProvider>(), _host.Gate());
        _host.Answer("wbsearchentities", Found).Answer("props=labels%7Caliases%7Cclaims", Candidates).Answer("props=labels%7Caliases&", Linked);
    }

    [Fact]
    public async Task The_book_series_is_told_from_the_film_series_and_its_successor_is_read()
    {
        var series = (await _provider.FindSeriesAsync("Harbour", "Ada Example", Token)).Value!;

        series.Books.Should().Be(3);
        series.Next!.Name.Should().Be("Lantern Trilogy");
        series.Next.OtherNames.Should().Equal("The Lanterns", "Lantern");
        series.Next.PageUrl.Should().Be("https://www.wikidata.org/wiki/Q30");
        _host.Requests.Should().HaveCount(3);
    }

    [Theory]
    [InlineData(null, "https://github.com/axufuris/VoraMediaServer")]
    [InlineData("https://example.com/books", "https://example.com/books")]
    [InlineData("call me", "https://github.com/axufuris/VoraMediaServer")]
    public async Task Every_question_says_who_to_contact(string? entered, string sent)
    {
        if (entered != null) _host.Settings["contact"] = entered;

        await _provider.FindSeriesAsync("Harbour", "Ada Example", Token);

        _host.UserAgents.Should().HaveCount(3).And.AllBe($"Vora/1.2 ({sent})");
    }

    [Fact]
    public async Task The_contact_is_filled_in_and_a_wrong_one_is_pointed_out()
    {
        _provider.GetSettingDefinitions().Should().ContainSingle().Which.DefaultValue.Should().Be("https://github.com/axufuris/VoraMediaServer");

        (await _provider.TestConnectionAsync(new Dictionary<string, string> { ["contact"] = "call me" }, Token)).Success.Should().BeFalse();
        _host.Requests.Should().BeEmpty();
        (await _provider.TestConnectionAsync(new Dictionary<string, string>(), Token)).Success.Should().BeTrue();
        _host.UserAgents.Should().Equal("Vora/1.2 (https://github.com/axufuris/VoraMediaServer)");
    }

    [Theory]
    [InlineData("Harbour", "Bo Sample")]
    [InlineData("Harbour Lights", "Ada Example")]
    [InlineData("Harbour", "")]
    public async Task Another_author_or_another_name_is_not_taken(string name, string author)
    {
        (await _provider.FindSeriesAsync(name, author, Token)).Status.Should().Be(CatalogStatus.NotFound);
    }

    [Fact]
    public async Task Nothing_known_by_the_name_is_not_found()
    {
        _host.Answer("wbsearchentities", """{"search":[]}""");

        (await _provider.FindSeriesAsync("Harbour", "Ada Example", Token)).Status.Should().Be(CatalogStatus.NotFound);
    }

    [Theory]
    [InlineData("wbsearchentities")]
    [InlineData("props=labels%7Caliases%7Cclaims")]
    [InlineData("props=labels%7Caliases&")]
    public async Task A_busy_service_is_unavailable_not_an_answer(string step)
    {
        _host.Answer(step, "", HttpStatusCode.TooManyRequests, ("Retry-After", "3600"));

        (await _provider.FindSeriesAsync("Harbour", "Ada Example", Token)).Status.Should().Be(CatalogStatus.Unavailable);
    }
}

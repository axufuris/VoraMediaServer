using System.Net;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.Metron;

namespace Vora.Application.Tests.Plugins.Catalog;

public sealed class MetronComicProviderTests
{
    private const string SeriesList = """
        {"count":2,"next":null,"previous":null,"results":[
          {"id":15,"series":"Asgardians of the Galaxy (2018)","year_began":2018,"year_end":2019,"volume":1,"issue_count":10,"publisher":{"id":1,"name":"Marvel"},"series_type":{"id":13,"name":"Single Issue"},"cv_id":112161,"gcd_id":null},
          {"id":16,"series":"Asgardians of the Galaxy (2018)","year_began":2018,"year_end":null,"volume":1,"issue_count":2,"publisher":{"id":1,"name":"Marvel"},"series_type":{"id":10,"name":"Trade Paperback"},"cv_id":null,"gcd_id":null}]}
        """;
    private const string Series = """
        {"id":15,"name":"Asgardians of the Galaxy","sort_name":"Asgardians of the Galaxy","alt_names":["Asgardians"],"language":"en","volume":1,"series_type":{"id":13,"name":"Single Issue"},"status":"Completed","publisher":{"id":1,"name":"Marvel"},"imprint":null,"year_began":2018,"year_end":2019,"desc":"Gods in space.","issue_count":10,"genres":[{"id":1,"name":"Super-Hero"}],"associated":[],"cv_id":112161,"gcd_id":null,"resource_url":"https://metron.cloud/series/asgardians/","attribution":[{"source":"Wikipedia","url":"https://en.wikipedia.org/wiki/A"}]}
        """;
    private const string Issue = """
        {"id":50,"series":{"id":15,"name":"Asgardians of the Galaxy","volume":1,"year_began":2018},"number":"1","title":"","name":["The Infinity Armada"],"cover_date":"2018-11-01","store_date":"2018-09-05","rating":{"id":3,"name":"Teen Plus"},"isbn":"","upc":"75960608940900111","page":32,"desc":"It begins.","image":"https://static.metron.cloud/media/a.jpg",
         "arcs":[{"id":7,"name":"Infinity"}],"credits":[{"id":9,"creator":"Cullen Bunn","role":[{"id":1,"name":"Writer"},{"id":2,"name":"Plot"}]}],"characters":[{"id":4,"name":"Angela"}],"teams":[{"id":5,"name":"Asgardians"}],"cv_id":683000,"gcd_id":1,"resource_url":"https://metron.cloud/issue/a/","attribution":[]}
        """;

    private readonly CatalogTestHost _host = new();
    private readonly MetronComicProvider _provider;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public MetronComicProviderTests()
    {
        _host.Settings["api_token"] = "metron-token";
        _provider = new MetronComicProvider(_host, _host, _host.Logger<MetronComicProvider>(), _host.Gate());
        _host.Answer("/api/series/?", SeriesList).Answer("/api/series/15/", Series).Answer("/api/issue/50/", Issue);
    }

    [Fact]
    public async Task Without_a_token_it_stays_idle()
    {
        _host.Settings.Clear();

        (await _provider.IsConfiguredAsync(Token)).Should().BeFalse();
        (await _provider.FindSeriesAsync(new ComicSeriesQuery { Name = "Asgardians" }, Token)).Problem.Should().Be(CatalogProblem.NotConfigured);
        _host.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData(ComicPictureKind.StoryArc, "arc")]
    [InlineData(ComicPictureKind.Character, "character")]
    [InlineData(ComicPictureKind.Team, "team")]
    [InlineData(ComicPictureKind.Creator, "creator")]
    public async Task A_picture_comes_from_the_record_itself(ComicPictureKind kind, string resource)
    {
        _host.Answer($"/api/{resource}/9/", """{"id":9,"name":"Example","image":"https://static.metron.cloud/media/p.jpg","resource_url":"https://metron.cloud/p/"}""");

        (await _provider.GetPicturesAsync(kind, ["9"], Token)).Value.Should().Equal(new ComicPicture("9", "https://static.metron.cloud/media/p.jpg", "https://metron.cloud/p/"));
    }

    [Fact]
    public async Task A_comic_vine_id_finds_the_series_exactly_with_the_token_in_the_header_only()
    {
        var series = (await _provider.FindSeriesAsync(new ComicSeriesQuery { ComicVineId = "4050-112161" }, Token)).Value!;

        series.ProviderId.Should().Be("15");
        _host.Requests[0].Query.Should().Be("?cv_id=112161");
        _host.Authorizations.Should().OnlyContain(a => a == "Bearer metron-token");
        _host.Requests.Should().NotContain(r => r.AbsoluteUri.Contains("metron-token"));
    }

    [Fact]
    public async Task A_name_and_year_find_the_series_and_not_its_trade_paperback()
    {
        var series = (await _provider.FindSeriesAsync(new ComicSeriesQuery { Name = "The Asgardians of the Galaxy", YearBegan = 2018 }, Token)).Value!;

        series.Should().BeEquivalentTo(new { ProviderId = "15", ComicVineId = "112161", Name = "Asgardians of the Galaxy", Volume = 1, YearBegan = 2018, YearEnded = 2019, Publisher = "Marvel", Status = "Completed", Language = "en", Description = "Gods in space.", IssueCount = 10 });
        series.Genres.Should().Equal("Super-Hero");
        series.TextSources.Should().Equal(new CatalogCredit("Wikipedia", "https://en.wikipedia.org/wiki/A"));
        _host.Requests[0].Query.Should().Be("?q=asgardians%20of%20the%20galaxy&year_began=2018");
    }

    [Fact]
    public async Task Every_page_of_a_series_is_read()
    {
        _host.Answer("issue_list/?page=1", """{"next":"https://metron.cloud/api/series/15/issue_list/?page=2","results":[{"id":50,"series":{"id":15},"number":"1","cover_date":"2018-11-01","store_date":"2018-09-05","image":"https://static.metron.cloud/a.jpg"}]}""")
            .Answer("issue_list/?page=2", """{"next":null,"results":[{"id":51,"series":{"id":15},"number":"2","cover_date":"2018-12-01","store_date":null,"image":null}]}""");

        var issues = (await _provider.GetSeriesIssuesAsync("15", Token)).Value!;

        issues.Select(i => i.Number).Should().Equal("1", "2");
        issues[0].StoreDate.Should().Be(new DateOnly(2018, 9, 5));
    }

    [Fact]
    public async Task An_issue_number_finds_the_issue_with_its_creators_and_rating()
    {
        _host.Answer("/api/issue/?series_id=15&number=1", """{"next":null,"results":[{"id":50,"number":"1"}]}""");

        var issue = (await _provider.FindIssueAsync(new ComicIssueQuery { SeriesProviderId = "15", Number = "001" }, Token)).Value!;

        issue.Should().BeEquivalentTo(new { ProviderId = "50", SeriesProviderId = "15", ComicVineId = "683000", Number = "1", Title = "The Infinity Armada", AgeRating = "Teen Plus", PageCount = 32, Upc = "75960608940900111", Description = "It begins." });
        issue.Isbn.Should().BeNull();
        issue.Credits.Should().ContainSingle().Which.Roles.Should().Equal("Writer", "Plot");
        issue.Characters.Should().Equal(new ComicReference("4", "Angela"));
        issue.StoryArcs.Should().Equal(new ComicReference("7", "Infinity"));
    }

    [Fact]
    public async Task The_connection_test_says_when_the_token_is_refused()
    {
        _host.Answer("series_type", """{"detail":"Invalid token."}""", HttpStatusCode.Unauthorized);

        var result = await _provider.TestConnectionAsync(new Dictionary<string, string> { ["api_token"] = "typed" }, Token);

        result.Success.Should().BeFalse();
        result.Message.Should().Be("Metron refused these credentials.");
        _host.Authorizations.Should().Equal("Bearer typed");
    }
}

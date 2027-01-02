using System.Net;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.ComicVine;

namespace Vora.Application.Tests.Plugins.Catalog;

public sealed class ComicVineComicProviderTests
{
    private const string Volume = """
        {"aliases":"FF\r\nFantastic 4","count_of_issues":416,"deck":null,"description":"<p>The first family.</p><h4>List</h4>","id":2045,"image":{"super_url":"https://comicvine.gamespot.com/a/super.jpg","original_url":"https://comicvine.gamespot.com/a/original.jpg"},"name":"Fantastic Four","publisher":{"id":31,"name":"Marvel"},"site_detail_url":"https://comicvine.gamespot.com/fantastic-four/4050-2045/","start_year":"1961"}
        """;

    private readonly CatalogTestHost _host = new();
    private readonly ComicVineComicProvider _provider;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ComicVineComicProviderTests()
    {
        _host.Settings["api_key"] = "cv-key";
        _provider = new ComicVineComicProvider(_host, _host, _host.Logger<ComicVineComicProvider>(), _host.Gate());
    }

    private static string Ok(string results, int total = 1) => $$"""{"error":"OK","status_code":1,"number_of_total_results":{{total}},"results":{{results}}}""";

    [Fact]
    public async Task Without_a_key_it_stays_idle()
    {
        _host.Settings.Clear();

        (await _provider.FindSeriesAsync(new ComicSeriesQuery { Name = "Fantastic Four" }, Token)).Problem.Should().Be(CatalogProblem.NotConfigured);
        _host.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task A_volume_id_gives_the_series()
    {
        _host.Answer("/volume/4050-2045/", Ok(Volume));

        var series = (await _provider.FindSeriesAsync(new ComicSeriesQuery { ComicVineId = "4050-2045" }, Token)).Value!;

        series.Should().BeEquivalentTo(new { ProviderId = "2045", ComicVineId = "2045", Name = "Fantastic Four", YearBegan = 1961, Publisher = "Marvel", IssueCount = 416, CoverUrl = "https://comicvine.gamespot.com/a/super.jpg", PageUrl = "https://comicvine.gamespot.com/fantastic-four/4050-2045/" });
        series.OtherNames.Should().Equal("FF", "Fantastic 4");
        series.Description.Should().StartWith("The first family.");
    }

    [Fact]
    public async Task Pictures_of_many_characters_come_in_one_request()
    {
        _host.Answer("/characters/", Ok("""[{"id":6,"image":{"super_url":"https://comicvine.gamespot.com/a/torch.jpg"},"site_detail_url":"https://comicvine.gamespot.com/torch/4005-6/"},{"id":7,"image":{"super_url":"https://comicvine.gamespot.com/a/img_broken.png"}}]""", 2));

        var pictures = (await _provider.GetPicturesAsync(ComicPictureKind.Character, ["6", "7", "8"], Token)).Value!;

        pictures.Should().Equal(
            new ComicPicture("6", "https://comicvine.gamespot.com/a/torch.jpg", "https://comicvine.gamespot.com/torch/4005-6/"),
            new ComicPicture("7", null, null),
            new ComicPicture("8", null, null));
        _host.Requests.Should().ContainSingle().Which.Query.Should().Contain("filter=id:6%7C7%7C8");
    }

    [Fact]
    public async Task Pictures_are_asked_for_one_by_one_when_the_list_answers_something_else()
    {
        _host.Answer("/story_arcs/", Ok("""[{"id":900,"image":{"super_url":"https://comicvine.gamespot.com/a/other.jpg"}}]"""))
            .Answer("/story_arc/4045-8/", Ok("""{"id":8,"image":{"super_url":"https://comicvine.gamespot.com/a/origins.jpg"}}"""));

        var pictures = (await _provider.GetPicturesAsync(ComicPictureKind.StoryArc, ["8"], Token)).Value!;

        pictures.Should().Equal(new ComicPicture("8", "https://comicvine.gamespot.com/a/origins.jpg", null));
    }

    [Fact]
    public async Task A_name_and_year_choose_the_right_volume()
    {
        _host.Answer("/search/", Ok($$"""[{"id":1,"name":"Fantastic Four","start_year":"2018"},{{Volume}},{"id":3,"name":"Fantastic Four Annual","start_year":"1961"}]""", 3));

        (await _provider.FindSeriesAsync(new ComicSeriesQuery { Name = "Fantastic Four", YearBegan = 1961 }, Token)).Value!.ProviderId.Should().Be("2045");
    }

    [Fact]
    public async Task Long_series_are_read_a_hundred_issues_at_a_time()
    {
        _host.Answer("offset=0", Ok("""[{"id":10,"issue_number":"1","name":null,"cover_date":"1961-11-01","store_date":null,"volume":{"id":2045}}]""", 150))
            .Answer("offset=100", Ok("""[{"id":11,"issue_number":"101","volume":{"id":2045}}]""", 150));

        (await _provider.GetSeriesIssuesAsync("2045", Token)).Value!.Select(i => i.Number).Should().Equal("1", "101");
        _host.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task An_issue_number_finds_the_issue_with_its_creators()
    {
        _host.Answer("/issues/", Ok("""[{"id":10,"issue_number":"1","volume":{"id":2045}},{"id":12,"issue_number":"1.MU","volume":{"id":2045}}]""", 2))
            .Answer("/issue/4000-10/", Ok("""{"id":10,"issue_number":"1","name":"The Fantastic Four!","cover_date":"1961-11-01","volume":{"id":2045},"description":"<p>Origin.</p>","person_credits":[{"id":5,"name":"Jack Kirby","role":"penciler, cover"}],"character_credits":[{"id":6,"name":"Human Torch"}],"team_credits":[],"story_arc_credits":[{"id":8,"name":"Origins"}]}"""));

        var issue = (await _provider.FindIssueAsync(new ComicIssueQuery { SeriesProviderId = "2045", Number = "001" }, Token)).Value!;

        issue.Title.Should().Be("The Fantastic Four!");
        issue.CoverDate.Should().Be(new DateOnly(1961, 11, 1));
        issue.Credits.Should().ContainSingle().Which.Roles.Should().Equal("penciler", "cover");
        issue.StoryArcs.Should().Equal(new ComicReference("8", "Origins"));
    }

    [Theory]
    [InlineData(100, HttpStatusCode.Unauthorized, CatalogStatus.Unavailable, CatalogProblem.CredentialsRefused)]
    [InlineData(101, HttpStatusCode.OK, CatalogStatus.NotFound, CatalogProblem.None)]
    [InlineData(107, HttpStatusCode.OK, CatalogStatus.Unavailable, CatalogProblem.RateLimited)]
    [InlineData(104, HttpStatusCode.OK, CatalogStatus.Unavailable, CatalogProblem.Unreachable)]
    public async Task Its_own_status_codes_are_understood(int code, HttpStatusCode http, CatalogStatus status, CatalogProblem problem)
    {
        _host.Answer("/volume/", $$"""{"error":"x","status_code":{{code}},"results":[]}""", http);

        var answer = await _provider.FindSeriesAsync(new ComicSeriesQuery { ProviderId = "1" }, Token);

        answer.Status.Should().Be(status);
        answer.Problem.Should().Be(problem);
    }
}

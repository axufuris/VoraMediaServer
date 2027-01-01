using System.Net;
using Vora.Application.Tests.Plugins.Catalog;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.Kapowarr;

namespace Vora.Application.Tests.Plugins.RequestServers;

public sealed class KapowarrRequestProviderTests
{
    private const string Settings = """{"rootFolderId":2}""";
    private readonly RequestServerTestHost _host = new();
    private readonly CatalogTestHost.ManualTime _time = new();
    private readonly KapowarrRequestProvider _provider;
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static RequestServerConnection Server => RequestServerTestHost.Server;

    public KapowarrRequestProviderTests()
    {
        _provider = new KapowarrRequestProvider(_host, _host.Logger<KapowarrRequestProvider>(), new KapowarrReleases(_time));
        _host.Answer("GET /base/api/volumes?query=cv:4321", Ok("[]"))
            .Answer("GET /base/api/rootfolder", Ok("""[{"id":1,"folder":"/comics"},{"id":2,"folder":"/more"}]"""))
            .Answer("GET /base/api/activity/queue", Ok("[]"))
            .Answer("PUT /base/api/", Ok("null"))
            .Answer("POST /base/api/system/tasks", Ok("""{"id":1}"""), HttpStatusCode.Created);
    }

    private static string Ok(string result) => $$"""{"error":null,"result":{{result}}}""";
    private static string Error(string name, string result = "{}") => $$"""{"error":"{{name}}","result":{{result}}}""";

    private static string Issue(int id, bool monitored = true, bool hasFile = false, string date = "2026-01-10") =>
        $$"""{"id":{{id}},"volume_id":7,"comicvine_id":{{id + 1000}},"issue_number":"{{id}}","title":null,"date":"{{date}}","monitored":{{(monitored ? "true" : "false")}},"files":[{{(hasFile ? """{"id":1,"filepath":"/comics/a.cbz","size":5}""" : "")}}]}""";

    private static string Volume(bool monitored = true, bool keepsUp = true, params string[] issues) =>
        $$"""{"id":7,"comicvine_id":4321,"title":"Captain Sample","year":2025,"monitored":{{(monitored ? "true" : "false")}},"monitor_new_issues":{{(keepsUp ? "true" : "false")}},"issues":[{{string.Join(',', issues)}}]}""";

    private void Has(string volume) => _host.Answer("GET /base/api/volumes?query=cv:4321", Ok("""[{"id":7,"comicvine_id":4321,"title":"Captain Sample"}]""")).Answer("GET /base/api/volumes/7", Ok(volume));

    private Task<IReadOnlyList<RequestPartResult>> Request(string settings = Settings, params string[] issues) =>
        _provider.RequestAsync(Server, new ReadingRequest { Id = "4050-4321", IssueNumbers = issues }, settings, Token);

    private async Task<IReadOnlyList<RequestPartState>> State(params string[] issues) =>
        (await _provider.GetStateAsync(Server, new ReadingRequest { Id = "4321", IssueNumbers = issues }, Token)).Value!;

    [Fact]
    public async Task The_key_goes_in_the_query_and_never_in_the_path()
    {
        _host.Answer("GET /base/api/system/about", Ok("""{"version":"V1.3.2"}"""));

        (await _provider.TestConnectionAsync(Server, Token)).Should().BeEquivalentTo(new { Success = true, Message = "Connected to Kapowarr V1.3.2" });

        _host.Sent.Single().Address.Query.Should().Be("?api_key=made-up-key");
        _host.Sent.Single().Address.AbsolutePath.Should().Be("/base/api/system/about");
        _host.Sent.Single().Key.Should().BeNull();
    }

    [Theory]
    [InlineData("""{"error":"ApiKeyInvalid","result":{}}""", HttpStatusCode.Unauthorized, "Kapowarr refused the API key.")]
    [InlineData("""{"version":"5"}""", HttpStatusCode.OK, "The answer didn't come from Kapowarr. Check the address and URL base.")]
    public async Task A_failed_connection_test_says_what_is_wrong(string answer, HttpStatusCode status, string message)
    {
        _host.Answer("system/about", answer, status);

        (await _provider.TestConnectionAsync(Server, Token)).Should().BeEquivalentTo(new { Success = false, Message = message });
    }

    [Fact]
    public async Task It_offers_root_folders_and_no_quality_profiles()
    {
        (await _provider.GetRootFoldersAsync("books.test", 1234, false, "base", "made-up-key", Token)).Select(folder => (folder.Id, folder.Name)).Should().Equal(("1", "/comics"), ("2", "/more"));
        (await _provider.GetQualityProfilesAsync("books.test", 1234, false, "base", "made-up-key", Token)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_search_lists_series_and_says_which_are_there()
    {
        _host.Answer("volumes/search?query=captain", Ok("""[{"comicvine_id":4321,"title":"Captain Sample","year":2025,"publisher":"Sample Press","issue_count":12,"description":"<p>Flies.</p>","cover_link":"https://covers.test/c.jpg","already_added":7},{"comicvine_id":4322,"title":"Captain Sample Annual","already_added":null}]"""));

        var titles = (await _provider.FindTitlesAsync(Server, "captain", Token)).Value!;

        titles[0].Should().BeEquivalentTo(new { Id = "4321", Title = "Captain Sample", Year = 2025, Publisher = "Sample Press", IssueCount = 12, Description = "Flies.", CoverUrl = "https://covers.test/c.jpg", IsOnServer = true });
        titles[1].IsOnServer.Should().BeFalse();
    }

    [Fact]
    public async Task Its_own_missing_comic_vine_key_and_a_rate_limit_are_told_apart()
    {
        _host.Answer("volumes/search", Error("InvalidKeyValue", """{"key":"comicvine_api_key","value":""}"""), HttpStatusCode.BadRequest);
        (await _provider.FindTitlesAsync(Server, "captain", Token)).Problem.Should().Be(RequestProblem.NotSetUp);

        _host.Answer("volumes/search", Error("MetadataSourceRateLimitReached"), (HttpStatusCode)509);
        (await _provider.FindTitlesAsync(Server, "captain", Token)).Problem.Should().Be(RequestProblem.Busy);
    }

    [Fact]
    public async Task A_series_is_added_whole_and_kept_up_with()
    {
        _host.Answer("POST /base/api/volumes", Ok(Volume()), HttpStatusCode.Created);

        (await Request()).Should().ContainSingle().Which.IsAccepted.Should().BeTrue();

        _host.Changes.Single().Body.Should().Be("""{"comicvine_id":4321,"root_folder_id":2,"monitor":true,"monitoring_scheme":"all","monitor_new_issues":true,"auto_search":true,"special_version":"auto"}""");
    }

    [Fact]
    public async Task A_collected_edition_is_just_that_book()
    {
        _host.Answer("POST /base/api/volumes", Ok(Volume()), HttpStatusCode.Created);

        await _provider.RequestAsync(Server, new ReadingRequest { Id = "4321", IsCollectedEdition = true }, """{"rootFolderId":2,"searchOnAdd":false}""", Token);

        _host.Changes.Single().Json.GetProperty("monitor_new_issues").GetBoolean().Should().BeFalse();
        _host.Changes.Single().Json.GetProperty("auto_search").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Chosen_issues_are_the_only_ones_searched_for()
    {
        _host.Answer("POST /base/api/volumes", Ok(Volume(true, false, Issue(1, false), Issue(2, false), Issue(3, false))), HttpStatusCode.Created);

        var parts = await Request(Settings, "#002", "99");

        parts.Select(part => (part.IssueNumber, part.Problem)).Should().Equal(("#002", RequestProblem.None), ("99", RequestProblem.NotFound));
        var changes = _host.Changes.ToList();
        changes[0].Json.GetProperty("monitoring_scheme").GetString().Should().Be("none");
        changes[0].Json.GetProperty("auto_search").GetBoolean().Should().BeFalse();
        changes.Skip(1).Select(change => $"{change.Method} {change.Address.AbsolutePath} {change.Body}").Should().Equal(
            """PUT /base/api/issues/2 {"monitored":true}""",
            """POST /base/api/system/tasks {"cmd":"auto_search_issue","volume_id":7,"issue_id":2}""");
    }

    [Fact]
    public async Task A_run_it_has_lists_its_issues_and_one_it_lacks_is_not_found()
    {
        (await _provider.GetIssuesAsync(Server, "4321", Token)).Problem.Should().Be(RequestProblem.NotFound);

        Has(Volume(true, true, Issue(1, hasFile: true), Issue(2), Issue(3, false)));
        (await _provider.GetIssuesAsync(Server, "4321", Token)).Value?.Select(issue => (issue.Number, issue.IsOnServer, issue.IsWanted))
            .Should().Equal(("1", true, true), ("2", false, true), ("3", false, false));
    }

    [Fact]
    public async Task Chosen_issues_of_a_paused_series_do_not_wake_the_rest()
    {
        Has(Volume(false, true, Issue(1), Issue(2)));

        await Request(Settings, "2");

        _host.Changes.First().Address.AbsolutePath.Should().Be("/base/api/volumes/7");
        _host.Changes.First().Body.Should().Be("""{"monitored":true,"monitor_new_issues":false,"monitoring_scheme":"none"}""");
    }

    [Fact]
    public async Task A_series_it_already_follows_is_left_alone()
    {
        Has(Volume(true, true, Issue(1, hasFile: true), Issue(2)));

        (await Request()).Single().IsAccepted.Should().BeTrue();
        _host.Changes.Should().BeEmpty();
    }

    [Fact]
    public async Task A_series_it_only_half_follows_is_completed()
    {
        Has(Volume(true, false, Issue(1, hasFile: true), Issue(2, false)));

        (await Request()).Single().IsAccepted.Should().BeTrue();

        _host.Changes.Select(change => change.Body).Should().Equal("""{"monitor_new_issues":true,"monitoring_scheme":"all"}""", """{"cmd":"auto_search","volume_id":7}""");
    }

    [Fact]
    public async Task A_series_added_by_someone_else_meanwhile_is_still_a_success()
    {
        var calls = 0;
        _host.Answer("POST /base/api/volumes", Error("VolumeAlreadyAdded", """{"comicvine_id":4321,"volume_id":7}"""), HttpStatusCode.BadRequest);
        var provider = new KapowarrRequestProvider(new Turning(_host, () => { if (++calls == 4) Has(Volume(true, true, Issue(1))); }), _host.Logger<KapowarrRequestProvider>(), new KapowarrReleases(_time));

        (await provider.RequestAsync(Server, new ReadingRequest { Id = "4321" }, Settings, Token)).Single().IsAccepted.Should().BeTrue();
    }

    [Fact]
    public async Task Without_a_chosen_root_folder_it_asks_for_one_unless_there_is_only_one()
    {
        _host.Answer("POST /base/api/volumes", Ok(Volume()), HttpStatusCode.Created);
        (await Request("{}")).Single().Should().BeEquivalentTo(new { Problem = RequestProblem.NotSetUp, Message = "Choose Kapowarr's root folder in the request server's settings." });
        (await Request("""{"rootFolderId":9}""")).Single().Problem.Should().Be(RequestProblem.NotSetUp);
        _host.Changes.Should().BeEmpty();

        _host.Answer("GET /base/api/rootfolder", Ok("""[{"id":5,"folder":"/comics"}]"""));
        (await Request("{}")).Single().IsAccepted.Should().BeTrue();
        _host.Changes.Single().Json.GetProperty("root_folder_id").GetInt32().Should().Be(5);
    }

    [Fact]
    public async Task A_comic_without_a_comic_vine_id_is_never_sent()
    {
        (await _provider.RequestAsync(Server, new ReadingRequest { Id = "captain-sample" }, Settings, Token)).Single().Problem.Should().Be(RequestProblem.NotFound);
        _host.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task The_state_of_a_run_counts_its_issues()
    {
        (await State()).Single().Stage.Should().Be(RequestStage.NotRequested);

        Has(Volume(true, true, Issue(1, hasFile: true), Issue(2), Issue(3, false)));
        (await State()).Single().Should().BeEquivalentTo(new { Stage = RequestStage.Searching, Have = 1, Wanted = 2 });

        _host.Answer("activity/queue", Ok("""[{"id":1,"volume_id":7,"issue_id":null,"status":"downloading","progress":40.5,"size":100},{"id":2,"volume_id":8,"issue_id":null,"status":"downloading","progress":1,"size":100}]"""));
        (await State()).Single().Should().BeEquivalentTo(new { Stage = RequestStage.Downloading, Percent = 40 });

        _host.Answer("activity/queue", Ok("""[{"id":1,"volume_id":7,"issue_id":null,"status":"failed","progress":0,"size":100}]"""));
        Has(Volume(true, true, Issue(1, hasFile: true), Issue(3, false)));
        (await State()).Single().Stage.Should().Be(RequestStage.Available);
    }

    [Fact]
    public async Task An_issue_that_is_not_out_yet_does_not_keep_a_run_waiting()
    {
        Has(Volume(true, true, Issue(1, hasFile: true), Issue(2, date: "2027-02-10")));
        (await State()).Single().Should().BeEquivalentTo(new { Stage = RequestStage.Available, Have = 1, Wanted = 1 });

        Has(Volume(true, true, Issue(2, date: "2027-02-10")));
        (await State()).Single().Stage.Should().Be(RequestStage.Searching);
    }

    [Fact]
    public async Task The_state_of_chosen_issues_is_their_own()
    {
        Has(Volume(true, false, Issue(1, hasFile: true), Issue(2), Issue(3), Issue(4, false)));
        _host.Answer("activity/queue", Ok("""[{"id":1,"volume_id":7,"issue_id":3,"status":"downloading","progress":5000000,"size":-1}]"""));

        var states = await State("1", "2", "3", "4", "99");

        states.Select(state => state.Stage).Should().Equal(RequestStage.Available, RequestStage.Searching, RequestStage.Downloading, RequestStage.NotRequested, RequestStage.NotRequested);
        states[2].Percent.Should().BeNull();
    }

    [Fact]
    public async Task Upcoming_issues_come_from_the_series_it_follows_and_are_kept_for_an_hour()
    {
        _host.Answer("volumes?filter=monitored", Ok("""[{"id":7},{"id":8}]""")).Answer("GET /base/api/volumes/7", Ok(Volume(true, true, Issue(1, hasFile: true), Issue(2, date: "2026-02-10"), Issue(3, false), Issue(4, date: "2026-03-10"))))
            .Answer("GET /base/api/volumes/8", Ok("""{"id":8,"comicvine_id":5000,"title":"Other","issues":[{"id":20,"comicvine_id":2020,"issue_number":"1","date":null,"monitored":true,"files":[]}]}"""));
        Task<RequestAnswer<IReadOnlyList<UpcomingRelease>>> Read() => _provider.GetUpcomingAsync(Server, new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 28), Token);

        var releases = (await Read()).Value!;

        releases.Select(release => (release.Id, release.TitleId, release.Title, release.IsOnServer)).Should().Equal(("1001", "4321", "Captain Sample #1", true), ("1002", "4321", "Captain Sample #2", false));
        await Read();
        _host.Sent.Should().HaveCount(3);
        _time.Now += KapowarrReleases.Fresh;
        await Read();
        _host.Sent.Should().HaveCount(6);
    }

    [Fact]
    public async Task A_series_that_does_not_answer_is_left_out_and_asked_again_soon()
    {
        _host.Answer("volumes?filter=monitored", Ok("""[{"id":7},{"id":8}]""")).Answer("GET /base/api/volumes/7", Ok(Volume(true, true, Issue(1))));
        Task<RequestAnswer<IReadOnlyList<UpcomingRelease>>> Read() => _provider.GetUpcomingAsync(Server, new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 28), Token);

        (await Read()).Value.Should().ContainSingle();
        _host.Warnings.Should().ContainSingle().Which.Should().Contain("1 of 2");
        _time.Now += KapowarrReleases.FreshWhenIncomplete;
        await Read();

        _host.Sent.Should().HaveCount(6);
    }

    private sealed class Turning(IHttpClientFactory inner, Action before) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            before();
            return inner.CreateClient(name);
        }
    }
}

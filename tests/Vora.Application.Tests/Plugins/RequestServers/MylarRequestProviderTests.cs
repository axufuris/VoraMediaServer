using Vora.Application.Tests.Plugins.Catalog;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.Mylar;

namespace Vora.Application.Tests.Plugins.RequestServers;

public sealed class MylarRequestProviderTests
{
    private readonly RequestServerTestHost _host = new();
    private readonly CatalogTestHost.ManualTime _time = new();
    private readonly MylarRequestProvider _provider;
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static RequestServerConnection Server => RequestServerTestHost.Server;

    public MylarRequestProviderTests()
    {
        _provider = new MylarRequestProvider(_host, _host.Logger<MylarRequestProvider>(), _time);
        _host.Answer("cmd=getComic", Comic("[]"))
            .Answer("cmd=addComic", """{"success":true,"data":"Successfully queued up addding id: 4321"}""")
            .Answer("cmd=changeStatus", """{"success":true,"data":"Updated 2 Issues from a status of Skipped to Wanted"}""")
            .Answer("cmd=queueIssue", "OK")
            .Answer("cmd=resumeComic", "OK");
    }

    private static string Comic(string comic, params string[] issues) => $$"""{"success":true,"data":{"comic":{{comic}},"issues":[{{string.Join(',', issues)}}],"annuals":[]} }""";
    private static string Series(string status, params string[] issues) => Comic($$"""[{"id":"4321","name":"Captain Sample","status":"{{status}}","year":"2025"}]""", issues);
    private static string Issue(int number, string status) => $$"""{"id":"{{number + 1000}}","name":"Part {{number}}","number":"{{number}}","releaseDate":"2026-01-10","issueDate":"2026-03-01","status":"{{status}}"}""";

    private Task<IReadOnlyList<RequestPartResult>> Request(params string[] issues) =>
        _provider.RequestAsync(Server, new ReadingRequest { Id = "4050-4321", IssueNumbers = issues }, "{}", Token);

    private async Task<IReadOnlyList<RequestPartState>> State(params string[] issues) =>
        (await _provider.GetStateAsync(Server, new ReadingRequest { Id = "4321", IssueNumbers = issues }, Token)).Value ?? [];

    private IEnumerable<string> Calls => _host.Sent.Select(call => call.Address.Query.Replace("?apikey=made-up-key&cmd=", string.Empty));

    private void AnswerInTurn(string call, params string[] answers)
    {
        var left = new Queue<string>(answers);
        _host.Answer(call, () => left.Count > 1 ? left.Dequeue() : left.Peek());
    }

    [Theory]
    [InlineData("""{"success":true,"data":{"current_version":"abc","install_type":"docker"}}""", true, "Connected to Mylar3")]
    [InlineData("""{"success":false,"error":{"code":460,"message":"Incorrect API key"}}""", false, "Mylar3 refused the API key.")]
    [InlineData("""{"success":false,"error":{"code":460,"message":"API not enabled"}}""", false, "Turn on the API in Mylar3 under Settings, Web Interface.")]
    [InlineData("""{"version":"5"}""", false, "The answer didn't come from Mylar3. Check the address and URL base.")]
    [InlineData("<html>Sign in</html>", false, "The answer didn't come from Mylar3. Check the address and URL base.")]
    public async Task The_connection_test_says_what_is_wrong(string answer, bool isFine, string message)
    {
        _host.Answer("GET /base/api?apikey=made-up-key&cmd=getVersion", answer);

        (await _provider.TestConnectionAsync(Server, Token)).Should().BeEquivalentTo(new { Success = isFine, Message = message });
    }

    [Fact]
    public async Task A_search_lists_series_and_says_which_are_there()
    {
        _host.Answer("cmd=findComic&name=captain", """[{"name":"Captain Sample","comicyear":"2025","comicid":"4321","issues":"12","comicimage":"https://covers.test/c.jpg","publisher":"Sample Press","description":"<p>Flies.</p>","haveit":{"comicid":"4321","status":"Active"}},{"name":"Captain Sample Annual","comicyear":"0000","comicid":"4322","issues":"1","comicimage":"None","haveit":"No"}]""");

        var titles = (await _provider.FindTitlesAsync(Server, "captain", Token)).Value ?? [];

        titles.Should().HaveCount(2);
        titles[0].Should().BeEquivalentTo(new { Id = "4321", Title = "Captain Sample", Year = 2025, Publisher = "Sample Press", IssueCount = 12, Description = "Flies.", CoverUrl = "https://covers.test/c.jpg", IsOnServer = true });
        titles[1].Should().BeEquivalentTo(new { Year = (int?)null, CoverUrl = (string?)null, IsOnServer = false });
    }

    [Fact]
    public async Task A_new_series_is_added_and_its_issues_wanted_once_they_are_read()
    {
        AnswerInTurn("cmd=getComic", Comic("[]"), Comic("[]"), Series("Loading"), Series("Active", Issue(1, "Skipped"), Issue(2, "Skipped")));

        (await Request()).Should().ContainSingle().Which.IsAccepted.Should().BeTrue();

        Calls.Where(call => !call.StartsWith("getComic")).Should().Equal("addComic&id=4321", "changeStatus&id=4321&status_from=Skipped&status_to=Wanted");
        _time.Waits.Should().HaveCount(3);
    }

    [Fact]
    public async Task A_series_that_takes_too_long_to_read_is_to_be_sent_again()
    {
        AnswerInTurn("cmd=getComic", Comic("[]"), Series("Loading"));

        var result = (await Request()).Single();

        result.Problem.Should().Be(RequestProblem.Busy);
        result.Message.Should().Contain("Send the request again");
        Calls.Should().NotContain(call => call.StartsWith("changeStatus"));
    }

    [Fact]
    public async Task One_issue_is_queued_alone_and_a_paused_series_is_woken()
    {
        AnswerInTurn("cmd=getComic", Series("Paused", Issue(1, "Skipped"), Issue(2, "Skipped")), Series("Active", Issue(1, "Skipped"), Issue(2, "Wanted")));

        var results = await Request("002", "9");

        results.Select(part => (part.IssueNumber, part.Problem)).Should().Equal(("002", RequestProblem.None), ("9", RequestProblem.NotFound));
        Calls.Where(call => !call.StartsWith("getComic")).Should().Equal("resumeComic&id=4321", "queueIssue&id=1002");
    }

    [Fact]
    public async Task A_search_that_outlasts_the_wait_still_counts_when_the_issue_was_marked()
    {
        AnswerInTurn("cmd=getComic", Series("Active", Issue(1, "Skipped"), Issue(2, "Skipped")), Series("Active", Issue(1, "Wanted"), Issue(2, "Skipped")));
        _host.Throw("cmd=queueIssue", new TaskCanceledException());

        (await Request("1", "2")).Select(part => part.Problem).Should().Equal(RequestProblem.None, RequestProblem.Unreachable);
    }

    [Fact]
    public async Task What_is_already_wanted_is_not_asked_for_again()
    {
        _host.Answer("cmd=getComic", Series("Active", Issue(1, "Downloaded"), Issue(2, "Wanted")));

        (await Request()).Single().IsAccepted.Should().BeTrue();
        (await Request("2")).Single().IsAccepted.Should().BeTrue();

        Calls.Should().OnlyContain(call => call.StartsWith("getComic"));
    }

    [Fact]
    public async Task Progress_follows_the_issues_that_were_asked_for()
    {
        (await State()).Single().Stage.Should().Be(RequestStage.NotRequested);

        _host.Answer("cmd=getComic", Series("Active", Issue(1, "Downloaded"), Issue(2, "Snatched"), Issue(3, "Wanted"), Issue(4, "Skipped"), Issue(5, "Failed")));

        (await State()).Single().Should().BeEquivalentTo(new { Stage = RequestStage.Downloading, Have = 1, Wanted = 4 });
        (await State("1", "2", "3", "4", "5", "6")).Select(part => part.Stage).Should().Equal(RequestStage.Available, RequestStage.Downloading, RequestStage.Searching, RequestStage.NotRequested, RequestStage.NeedsAttention, RequestStage.NotRequested);
    }

    [Fact]
    public async Task Issues_of_a_series_it_has_say_what_is_there()
    {
        (await _provider.GetIssuesAsync(Server, "4321", Token)).Problem.Should().Be(RequestProblem.NotFound);

        _host.Answer("cmd=getComic", Series("Active", Issue(1, "Downloaded"), Issue(2, "Wanted"), Issue(3, "Skipped")));

        ((await _provider.GetIssuesAsync(Server, "4321", Token)).Value ?? []).Select(issue => (issue.Number, issue.IsOnServer, issue.IsWanted, issue.Date))
            .Should().Equal(("1", true, false, new DateOnly(2026, 1, 10)), ("2", false, true, new DateOnly(2026, 1, 10)), ("3", false, false, new DateOnly(2026, 1, 10)));
    }

    [Fact]
    public async Task The_calendar_lists_wanted_issues_and_the_ones_of_this_week()
    {
        _host.Answer("cmd=getWanted", """{"issues":[{"ComicName":"Captain Sample","Issue_Number":"3","IssueName":null,"ReleaseDate":"2026-01-14","IssueDate":"2026-03-01","ComicID":"4321","IssueID":"1003"},{"ComicName":"Captain Sample","Issue_Number":"4","ReleaseDate":"0000-00-00","IssueDate":"2026-01-20","ComicID":"4321","IssueID":"1004"},{"ComicName":"Captain Sample","Issue_Number":"1","ReleaseDate":"2020-01-01","ComicID":"4321","IssueID":"1001"}]}""")
            .Answer("cmd=getUpcoming", """[{"ComicName":"CAPTAIN SAMPLE","DisplayComicName":"Captain Sample","IssueNumber":"2","ComicID":"4321","IssueID":"1002","IssueDate":"2026-01-07","Status":"Downloaded"},{"ComicName":"CAPTAIN SAMPLE","IssueNumber":"3","ComicID":"4321","IssueID":"1003","IssueDate":"2026-01-14","Status":"Wanted"}]""");

        var releases = (await _provider.GetUpcomingAsync(Server, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), Token)).Value ?? [];

        releases.Select(release => (release.Title, release.TitleId, release.Date.Day, release.IsOnServer))
            .Should().BeEquivalentTo([("Captain Sample #3", "4321", 14, false), ("Captain Sample #4", "4321", 20, false), ("Captain Sample #2", "4321", 7, true)]);
    }

    [Fact]
    public async Task A_server_that_is_off_is_not_read_as_not_having_it()
    {
        _host.Throw("cmd=getComic", new HttpRequestException("refused"));

        (await _provider.GetStateAsync(Server, new ReadingRequest { Id = "4321" }, Token)).Problem.Should().Be(RequestProblem.Unreachable);
        (await Request()).Single().Message.Should().NotContain("made-up-key");
        Calls.Should().NotContain(call => call.StartsWith("addComic"));
    }
}

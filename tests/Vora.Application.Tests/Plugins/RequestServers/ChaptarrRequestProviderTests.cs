using System.Net;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.Chaptarr;

namespace Vora.Application.Tests.Plugins.RequestServers;

public sealed class ChaptarrRequestProviderTests
{
    private readonly RequestServerTestHost _host = new();
    private readonly ChaptarrRequestProvider _provider;
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static RequestServerConnection Server => RequestServerTestHost.Server;

    public ChaptarrRequestProviderTests()
    {
        _provider = new ChaptarrRequestProvider(_host, _host.Logger<ChaptarrRequestProvider>());
        _host.Answer("GET /base/api/v1/pendingauthorimport", "[]").Answer("GET /base/api/v1/queue/details", "[]");
    }

    private static string Book(string format, int id = 0, bool monitored = false, bool hasFiles = false, string work = "hc:77") => $$"""
        {"id":{{id}},"title":"The Paper Lighthouse","seriesTitle":"Harbour Tales #2.5","seriesLabels":["Harbour Tales #2.5","Lamps"],"foreignBookId":"{{work}}","hardcoverBookId":"{{work}}","goodreadsWorkId":"gr:900","mediaType":"{{format}}","monitored":{{(monitored ? "true" : "false")}},"hasFiles":{{(hasFiles ? "true" : "false")}},"releaseDate":"2024-03-05T00:00:00Z","overview":"<p>A keeper.</p>","remoteCover":"https://covers.test/a.jpg","addOptions":{"addType":"automatic"},"author":{"id":0,"authorName":"Ada Example","foreignAuthorId":"hc:5"},"editions":[{"foreignEditionId":"hc:501","title":"The Paper Lighthouse"}]}
        """;

    private void Lookup(string format, params string[] books) => _host.Answer($"book/lookup?term=hc:77&mediaType={format}", $"[{string.Join(',', books)}]");

    private Task<IReadOnlyList<RequestPartResult>> Request(string settings = "{}", params BookFormat[] formats) =>
        _provider.RequestAsync(Server, new ReadingRequest { Id = "hc:77", Formats = formats }, settings, Token);

    private async Task<RequestPartState> State(BookFormat format = BookFormat.EBook) =>
        (await _provider.GetStateAsync(Server, new ReadingRequest { Id = "hc:77", Formats = [format] }, Token)).Value!.Single();

    [Fact]
    public async Task The_key_goes_in_a_header_and_never_in_the_address()
    {
        _host.Answer("GET /base/api/v1/system/status", """{"appName":"Chaptarr","version":"0.9.1002.0"}""");

        var result = await _provider.TestConnectionAsync(Server, Token);

        result.Should().BeEquivalentTo(new { Success = true, Message = "Connected to Chaptarr 0.9.1002.0" });
        _host.Sent.Single().Key.Should().Be("made-up-key");
        _host.Sent.Single().Address.AbsoluteUri.Should().NotContain("made-up-key");
    }

    [Theory]
    [InlineData("""{"appName":"Readarr","version":"0.4"}""", HttpStatusCode.OK, "That address is Readarr, not Chaptarr.")]
    [InlineData("<html></html>", HttpStatusCode.OK, "The answer didn't come from Chaptarr. Check the address and URL base.")]
    [InlineData("", HttpStatusCode.Unauthorized, "Chaptarr refused the API key.")]
    [InlineData("", HttpStatusCode.Redirect, "Chaptarr sent Vora to another address. Check the port, SSL and URL base.")]
    public async Task A_failed_connection_test_says_what_is_wrong(string answer, HttpStatusCode status, string message)
    {
        _host.Answer("system/status", answer, status);

        (await _provider.TestConnectionAsync(Server, Token)).Should().BeEquivalentTo(new { Success = false, Message = message });
    }

    [Fact]
    public async Task A_server_that_is_off_or_slow_is_unreachable_but_a_cancelled_call_stays_cancelled()
    {
        _host.Throw("rootfolder", new HttpRequestException("refused"));
        (await _provider.GetChoicesAsync(Server, Token)).Problem.Should().Be(RequestProblem.Unreachable);

        _host.Throw("rootfolder", new TaskCanceledException());
        (await _provider.GetChoicesAsync(Server, Token)).Problem.Should().Be(RequestProblem.Unreachable);

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await FluentActions.Awaiting(() => _provider.GetChoicesAsync(Server, cancelled.Token)).Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Files_come_with_the_ids_of_their_work_and_books_without_a_file_are_left_out()
    {
        _host.Answer("GET /base/api/v1/book", $"[{Book("ebook", 4, hasFiles: true)},{Book("audiobook", 5, hasFiles: true, work: "gb:x")},{Book("ebook", 6)}]")
            .Answer("bookfile?bookId=4&bookId=5", """[{"id":1,"bookId":4,"path":"/ebooks/Ada Example/Lamp/lamp.epub","size":5000000000},{"id":2,"bookId":5,"path":"/audio/Ada Example/Lamp/01.mp3"}]""");

        (await _provider.GetBookFilesAsync(Server, Token)).Value.Should().BeEquivalentTo(new ServerBookFile[]
        {
            new("/ebooks/Ada Example/Lamp/lamp.epub", 5000000000, ["gr:900", "hc:77"]),
            new("/audio/Ada Example/Lamp/01.mp3", null, ["gr:900"])
        });
    }

    [Fact]
    public async Task Root_folders_and_quality_profiles_say_which_format_they_take()
    {
        _host.Answer("rootfolder", """[{"id":1,"path":"/audio","folderType":1},{"id":2,"path":"/ebooks","folderType":2},{"id":3,"path":"/all","folderType":0}]""")
            .Answer("qualityprofile?mediaType=ebook", """[{"id":4,"name":"EPUB","profileType":"ebook"}]""")
            .Answer("qualityprofile?mediaType=audiobook", """[{"id":5,"name":"M4B","profileType":"audiobook"}]""");

        var choices = (await _provider.GetChoicesAsync(Server, Token)).Value!;

        choices.RootFolders.Should().BeEquivalentTo([
            new RequestServerChoice("/audio", "/audio", [BookFormat.Audiobook]),
            new RequestServerChoice("/ebooks", "/ebooks", [BookFormat.EBook]),
            new RequestServerChoice("/all", "/all", [BookFormat.EBook, BookFormat.Audiobook])]);
        choices.QualityProfiles.Should().BeEquivalentTo([new RequestServerChoice("4", "EPUB", [BookFormat.EBook]), new RequestServerChoice("5", "M4B", [BookFormat.Audiobook])]);
        (await _provider.GetQualityProfilesAsync("books.test", 1234, false, "/base/", "made-up-key", Token))
            .Should().BeEquivalentTo([new { Name = "EPUB", MediaTypes = new[] { "EBook" } }, new { Name = "M4B", MediaTypes = new[] { "Audiobook" } }]);
        _host.Sent.Should().OnlyContain(request => request.Address.AbsoluteUri.StartsWith("http://books.test:1234/base/api/v1/"));
    }

    [Fact]
    public async Task A_search_gives_one_title_with_both_its_formats()
    {
        _host.Answer("book/lookup?term=paper lighthouse", $"[{Book("audiobook", 8, hasFiles: true)},{Book("ebook")},{Book("ebook", work: "hc:78")}]");

        var titles = (await _provider.FindTitlesAsync(Server, " paper lighthouse ", Token)).Value!;

        titles.Select(title => title.Id).Should().Equal("hc:77", "hc:78");
        titles[0].Series.Should().Equal(new SeriesPlace("Harbour Tales", 2.5m), new SeriesPlace("Lamps", null));
        titles[0].Should().BeEquivalentTo(new { Title = "The Paper Lighthouse", Creator = "Ada Example", Year = 2024, Description = "A keeper.", CoverUrl = "https://covers.test/a.jpg", IsOnServer = true });
        titles[0].Formats.Should().Equal(BookFormat.EBook, BookFormat.Audiobook);
        titles[0].FormatsOnServer.Should().Equal(BookFormat.Audiobook);
    }

    [Fact]
    public async Task A_request_adds_only_the_asked_format_and_only_that_book()
    {
        Lookup("ebook", Book("ebook"));
        _host.Answer("POST /base/api/v1/book?mediaType=ebook", "12", HttpStatusCode.Created);

        var parts = await Request("""{"ebookRootFolderPath":"/ebooks","ebookQualityProfileId":4,"audiobookRootFolderPath":"/audio","audiobookQualityProfileId":5}""", BookFormat.EBook);

        parts.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Format = BookFormat.EBook, IsAccepted = true });
        var body = _host.Changes.Single().Json;
        body.GetProperty("mediaType").GetString().Should().Be("ebook");
        body.GetProperty("monitored").GetBoolean().Should().BeTrue();
        body.GetProperty("foreignBookId").GetString().Should().Be("hc:77");
        body.GetProperty("addOptions").GetProperty("searchForNewBook").GetBoolean().Should().BeTrue();
        var author = body.GetProperty("author");
        author.GetProperty("foreignAuthorId").GetString().Should().Be("hc:5");
        author.GetProperty("ebookRootFolderPath").GetString().Should().Be("/ebooks");
        author.GetProperty("ebookQualityProfileId").GetInt32().Should().Be(4);
        author.GetProperty("ebookMonitorNewItems").GetString().Should().Be("none");
        author.GetProperty("addOptions").GetProperty("monitor").GetString().Should().Be("none");
        author.EnumerateObject().Select(property => property.Name).Should().NotContain(name => name.StartsWith("audiobook"));
    }

    [Fact]
    public async Task The_settings_can_add_the_other_format_follow_the_author_and_leave_the_search_out()
    {
        Lookup("ebook", Book("ebook"));
        Lookup("audiobook", Book("audiobook"));
        _host.Answer("POST /base/api/v1/book", "12", HttpStatusCode.Created);

        (await Request("""{"audiobookRequestAddsEbook":true,"monitorNewBooks":true,"searchOnAdd":false}""", BookFormat.Audiobook)).Select(part => part.Format).Should().Equal(BookFormat.Audiobook, BookFormat.EBook);

        _host.Changes.Select(change => change.Address.Query).Should().Equal("?mediaType=audiobook", "?mediaType=ebook");
        _host.Changes.First().Json.GetProperty("author").GetProperty("audiobookMonitorNewItems").GetString().Should().Be("new");
        _host.Changes.Should().OnlyContain(change => !change.Json.GetProperty("addOptions").GetProperty("searchForNewBook").GetBoolean());
    }

    [Fact]
    public async Task A_persons_own_choice_of_format_is_not_widened()
    {
        Lookup("ebook", Book("ebook"));
        _host.Answer("POST /base/api/v1/book", "12", HttpStatusCode.Created);

        var parts = await _provider.RequestAsync(Server, new ReadingRequest { Id = "hc:77", Formats = [BookFormat.EBook], OnlyTheseFormats = true }, """{"ebookRequestAddsAudiobook":true}""", Token);

        parts.Select(part => part.Format).Should().Equal(BookFormat.EBook);
    }

    [Fact]
    public async Task A_quality_profile_chosen_on_approval_counts_only_for_its_own_format()
    {
        Lookup("ebook", Book("ebook"));
        Lookup("audiobook", Book("audiobook"));
        _host.Answer("POST /base/api/v1/book", "12", HttpStatusCode.Created)
            .Answer("qualityprofile?mediaType=ebook", """[{"id":4},{"id":9}]""")
            .Answer("qualityprofile?mediaType=audiobook", """[{"id":5}]""");

        await Request("""{"qualityProfileId":9,"ebookQualityProfileId":4,"audiobookQualityProfileId":5}""", BookFormat.EBook, BookFormat.Audiobook);

        _host.Changes.First().Json.GetProperty("author").GetProperty("ebookQualityProfileId").GetInt32().Should().Be(9);
        _host.Changes.Last().Json.GetProperty("author").GetProperty("audiobookQualityProfileId").GetInt32().Should().Be(5);
    }

    [Theory]
    [InlineData("{}", 6)]
    [InlineData("""{"ebookRootFolderPath":"/first"}""", 4)]
    public async Task Without_a_chosen_profile_it_sends_the_root_folders_because_a_new_author_needs_one(string settings, int profile)
    {
        Lookup("ebook", Book("ebook"));
        _host.Answer("POST /base/api/v1/book", "12", HttpStatusCode.Created)
            .Answer("rootfolder?mediaType=ebook", """[{"path":"/none"},{"path":"/first/","ebookQualityProfileId":4,"isEffectiveDefaultEbook":false},{"path":"/main","ebookQualityProfileId":6,"isEffectiveDefaultEbook":true}]""");

        await Request(settings);

        _host.Changes.Single().Json.GetProperty("author").GetProperty("ebookQualityProfileId").GetInt32().Should().Be(profile);
    }

    [Fact]
    public async Task An_author_still_being_fetched_counts_as_accepted()
    {
        Lookup("ebook", Book("ebook"));
        _host.Answer("POST /base/api/v1/book", """{"pendingId":3,"message":"Waiting for the author"}""", HttpStatusCode.Accepted);

        (await Request()).Single().IsAccepted.Should().BeTrue();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task A_book_it_already_has_or_looks_for_is_not_sent_again(bool monitored, bool hasFiles)
    {
        Lookup("ebook", Book("ebook", 12, monitored, hasFiles));

        (await Request()).Single().IsAccepted.Should().BeTrue();
        _host.Changes.Should().BeEmpty();
    }

    [Fact]
    public async Task Several_copies_of_a_book_are_left_for_a_person_to_choose()
    {
        Lookup("ebook", Book("ebook", 12), Book("ebook", 13));

        (await Request()).Single().Problem.Should().Be(RequestProblem.Ambiguous);
        _host.Changes.Should().BeEmpty();
    }

    [Theory]
    [InlineData(HttpStatusCode.UnprocessableEntity, """{"message":"The work can't be imported"}""", RequestProblem.Refused, "Chaptarr: The work can't be imported")]
    [InlineData(HttpStatusCode.BadRequest, """[{"propertyName":"Author.EbookRootFolderPath","errorMessage":"Folder is missing"}]""", RequestProblem.Refused, "Chaptarr: Folder is missing")]
    [InlineData(HttpStatusCode.BadRequest, "\"No media type\"", RequestProblem.Refused, "Chaptarr: No media type")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "", RequestProblem.Busy, "Chaptarr answered with error 503.")]
    [InlineData(HttpStatusCode.Conflict, """{"message":"Two","candidates":[{"id":1},{"id":2}]}""", RequestProblem.Ambiguous, "Chaptarr has more than one match for this book. Choose one in Chaptarr.")]
    public async Task A_refused_request_keeps_the_reason(HttpStatusCode status, string answer, RequestProblem problem, string message)
    {
        Lookup("ebook", Book("ebook"));
        _host.Answer("POST /base/api/v1/book", answer, status);

        (await Request()).Single().Should().BeEquivalentTo(new { Problem = problem, Message = message });
    }

    [Theory]
    [InlineData("77")]
    [InlineData("tmdb:77")]
    [InlineData("hc:77&x=1")]
    [InlineData("")]
    public async Task An_id_it_does_not_know_is_never_sent(string id)
    {
        (await _provider.RequestAsync(Server, new ReadingRequest { Id = id }, "{}", Token)).Single().Problem.Should().Be(RequestProblem.NotFound);
        _host.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task A_lookup_that_answers_another_book_or_format_is_not_requested()
    {
        Lookup("ebook", Book("ebook", work: "hc:78"), Book("audiobook"));

        (await Request()).Single().Should().BeEquivalentTo(new { Problem = RequestProblem.NotFound, Message = "Chaptarr can't find an e-book of this title." });
    }

    [Fact]
    public async Task The_queues_own_call_logs_why_a_request_was_refused_and_never_the_key()
    {
        Lookup("ebook", Book("ebook"));
        _host.Answer("POST /base/api/v1/book", """{"message":"Nope"}""", HttpStatusCode.UnprocessableEntity);

        (await _provider.SubmitRequestAsync("hc:77", "The Paper Lighthouse", "books.test", 1234, false, "base", "made-up-key", "not json", Token)).Should().BeFalse();

        _host.Warnings.Should().ContainSingle().Which.Should().Contain("The Paper Lighthouse").And.Contain("Nope").And.NotContain("made-up-key");
    }

    [Fact]
    public async Task A_book_listed_only_because_its_author_is_there_is_not_requested()
    {
        Lookup("ebook", Book("ebook", 12));
        Lookup("audiobook", Book("audiobook"));

        (await State()).Stage.Should().Be(RequestStage.NotRequested);
        (await _provider.HasTitleAsync("hc:77", "books.test", 1234, false, "base", "made-up-key", Token)).Should().BeFalse();
    }

    [Fact]
    public async Task The_state_goes_from_requested_to_available()
    {
        Lookup("ebook", Book("ebook"));
        _host.Answer("pendingauthorimport", """[{"id":1,"ebookBooksToMonitor":["hc:77"],"audiobookBooksToMonitor":[]}]""");
        (await State()).Stage.Should().Be(RequestStage.Requested);

        Lookup("ebook", Book("ebook", 12, monitored: true));
        (await State()).Stage.Should().Be(RequestStage.Searching);

        _host.Answer("queue/details?bookIds=12", """[{"bookId":12,"status":"downloading","trackedDownloadState":"downloading","trackedDownloadStatus":"ok","size":200,"sizeleft":50}]""");
        (await State()).Should().BeEquivalentTo(new { Format = BookFormat.EBook, Stage = RequestStage.Downloading, Percent = 75 });

        _host.Answer("queue/details?bookIds=12", """[{"bookId":12,"status":"completed","trackedDownloadState":"importPending","size":200,"sizeleft":0}]""");
        (await State()).Stage.Should().Be(RequestStage.Importing);

        _host.Answer("queue/details?bookIds=12", """[{"bookId":12,"status":"warning","trackedDownloadState":"importBlocked","errorMessage":"No space"}]""");
        (await State()).Should().BeEquivalentTo(new { Stage = RequestStage.NeedsAttention, Message = "No space" });

        _host.Answer("queue/details?bookIds=12", """[{"bookId":12,"status":"delay","size":200,"sizeleft":200}]""");
        (await State()).Stage.Should().Be(RequestStage.Searching);

        Lookup("ebook", Book("ebook", 12, monitored: true, hasFiles: true));
        (await State()).Stage.Should().Be(RequestStage.Available);
    }

    [Fact]
    public async Task A_state_it_cannot_read_is_a_problem_and_not_an_answer()
    {
        _host.Answer("book/lookup", "", HttpStatusCode.ServiceUnavailable);

        (await _provider.GetStateAsync(Server, new ReadingRequest { Id = "hc:77" }, Token)).Should().BeEquivalentTo(new { Value = (object?)null, Problem = RequestProblem.Busy });
        await FluentActions.Awaiting(() => _provider.HasTitleAsync("hc:77", "books.test", 1234, false, "base", "made-up-key", Token)).Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Upcoming_books_keep_their_format_and_stay_inside_the_dates()
    {
        _host.Answer("calendar?start=2024-03-01&end=2024-04-01&unmonitored=false&includeAuthor=true", $"[{Book("ebook", 1)},{Book("audiobook", 2)},{Book("ebook", 3, work: "hc:78").Replace("2024-03-05", "2024-04-01")}]");

        var releases = (await _provider.GetUpcomingAsync(Server, new DateOnly(2024, 3, 1), new DateOnly(2024, 3, 31), Token)).Value!;

        releases.Select(release => (release.Id, release.TitleId, release.Format)).Should().Equal(("hc:77_ebook", "hc:77", BookFormat.EBook), ("hc:77_audiobook", "hc:77", BookFormat.Audiobook));
        releases[0].Should().BeEquivalentTo(new { Title = "The Paper Lighthouse", SubTitle = "Ada Example", Date = new DateOnly(2024, 3, 5), IsOnServer = false });
        releases[0].SeriesNames.Should().Equal("Harbour Tales", "Lamps");
    }
}

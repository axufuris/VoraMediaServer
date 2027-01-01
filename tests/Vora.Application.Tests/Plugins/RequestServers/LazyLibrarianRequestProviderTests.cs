using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.LazyLibrarian;

namespace Vora.Application.Tests.Plugins.RequestServers;

public sealed class LazyLibrarianRequestProviderTests
{
    private readonly RequestServerTestHost _host = new();
    private readonly LazyLibrarianRequestProvider _provider;
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static RequestServerConnection Server => RequestServerTestHost.Server;

    public LazyLibrarianRequestProviderTests()
    {
        _provider = new LazyLibrarianRequestProvider(_host, _host.Logger<LazyLibrarianRequestProvider>());
        _host.Answer("cmd=getAllBooks", "[]")
            .Answer("cmd=queueBook", "OK")
            .Answer("cmd=searchBook", "OK")
            .Answer("cmd=addBook", "true");
    }

    private static string Book(string id, string status, string audio, string date = "2026-01-10") =>
        $$"""{"AuthorName":"Ada Example","BookName":"The Paper Lighthouse","BookID":"{{id}}","BookDate":"{{date}}","BookImg":"cache/book/1.jpg","Status":"{{status}}","AudioStatus":"{{audio}}"}""";

    private Task<IReadOnlyList<RequestPartResult>> Request(string id = "ol:OL12W", string settings = "{}", params BookFormat[] formats) =>
        _provider.RequestAsync(Server, new ReadingRequest { Id = id, Formats = formats }, settings, Token);

    private async Task<RequestPartState> State(BookFormat format, string id = "ol:OL12W") =>
        ((await _provider.GetStateAsync(Server, new ReadingRequest { Id = id, Formats = [format] }, Token)).Value ?? []).Single();

    private IEnumerable<string> Calls => _host.Sent.Select(call => call.Address.Query.Replace("?apikey=made-up-key&cmd=", string.Empty));

    [Theory]
    [InlineData("""{"Success":true,"current_version":"abc"}""", "[OpenLibrary]", true, "Connected to LazyLibrarian")]
    [InlineData("""{"Success":false,"Data":"","Error":{"Code":401,"Message":"Incorrect API key"}}""", "", false, "LazyLibrarian refused the API key.")]
    [InlineData("Incorrect API key", "", false, "LazyLibrarian refused the API key.")]
    [InlineData("""{"Success":false,"Data":"","Error":{"Code":501,"Message":"API not enabled"}}""", "", false, "Turn on the API and generate a key in LazyLibrarian under Config, Interface.")]
    [InlineData("""{"Success":true,"current_version":"abc"}""", """{"Success":false,"Data":"","Error":{"Code":405,"Message":"Command: readCFG not available with read-only api access key, try cmd=help"}}""", false, "That is LazyLibrarian's read-only key. Requests need its full API key.")]
    [InlineData("<html></html>", "", false, "The answer didn't come from LazyLibrarian. Check the address and URL base.")]
    public async Task The_connection_test_says_what_is_wrong(string version, string setting, bool isFine, string message)
    {
        _host.Answer("GET /base/api?apikey=made-up-key&cmd=getVersion", version).Answer("cmd=readCFG", setting);

        (await _provider.TestConnectionAsync(Server, Token)).Should().BeEquivalentTo(new { Success = isFine, Message = message });
    }

    [Fact]
    public async Task A_search_puts_the_best_match_first_and_keeps_where_the_id_is_from()
    {
        _host.Answer("cmd=findBook&name=paper lighthouse", """[{"bookid":"77","bookname":"Paper","authorname":"Bo Example","bookdate":"0000","bookimg":"images/nocover.png","highest_fuzz":40,"source":"HardCover"},{"bookid":"OL12W","bookname":"The Paper Lighthouse","authorname":"Ada Example","bookdate":"2011","bookpub":"Sample Press","bookdesc":"<b>Calm.</b>","bookimg":"https://covers.test/1.jpg","highest_fuzz":98.5,"source":"OpenLibrary"},{"bookid":"a b","bookname":"Broken"},{"bookid":"9","bookname":"Old"}]""");

        var titles = (await _provider.FindTitlesAsync(Server, "paper lighthouse", Token)).Value ?? [];

        titles.Select(title => title.Id).Should().Equal("ol:OL12W", "hc:77", "ll:9");
        titles[0].Should().BeEquivalentTo(new { Title = "The Paper Lighthouse", Creator = "Ada Example", Year = 2011, Publisher = "Sample Press", Description = "Calm.", CoverUrl = "https://covers.test/1.jpg" });
        titles[0].Formats.Should().Equal(BookFormat.EBook, BookFormat.Audiobook);
        titles[1].Should().BeEquivalentTo(new { Year = (int?)null, CoverUrl = (string?)null });
    }

    [Fact]
    public async Task A_book_it_has_is_marked_and_searched_for()
    {
        (await Request(formats: BookFormat.Audiobook)).Single().Should().BeEquivalentTo(new { Format = BookFormat.Audiobook, IsAccepted = true });

        Calls.Should().Equal("queueBook&id=OL12W&source=OpenLibrary&type=AudioBook", "searchBook&id=OL12W&source=OpenLibrary&type=AudioBook");
    }

    [Fact]
    public async Task A_new_book_is_added_first()
    {
        var answers = new Queue<string>(["Invalid id: OL12W", "OK"]);
        _host.Answer("cmd=queueBook", answers.Dequeue);

        (await Request(settings: """{"searchOnAdd":false}""")).Single().IsAccepted.Should().BeTrue();

        Calls.Should().Equal("queueBook&id=OL12W&source=OpenLibrary&type=eBook", "addBook&id=OL12W&source=OpenLibrary&wait=1", "queueBook&id=OL12W&source=OpenLibrary&type=eBook");
    }

    [Fact]
    public async Task A_book_it_will_not_add_or_is_still_adding_says_so()
    {
        _host.Answer("cmd=queueBook", "Invalid id: OL12W");
        (await Request()).Single().Should().BeEquivalentTo(new { Problem = RequestProblem.NotFound });

        _host.Throw("cmd=addBook", new TaskCanceledException());
        (await Request()).Single().Should().BeEquivalentTo(new { Problem = RequestProblem.Busy });
    }

    [Fact]
    public async Task A_book_it_already_has_counts_as_sent_and_an_id_of_its_own_names_no_source()
    {
        _host.Answer("cmd=queueBook", "Not queued, 9 is already Open. Use unqueueBook first to get it again");

        (await Request("ll:9")).Single().IsAccepted.Should().BeTrue();

        Calls.Should().Equal("queueBook&id=9&type=eBook");
    }

    [Theory]
    [InlineData("az:B012345678")]
    [InlineData("ol:OL1W&cmd=shutdown")]
    [InlineData("plain")]
    public async Task An_id_it_cannot_know_is_never_sent(string id)
    {
        (await Request(id)).Single().Problem.Should().Be(RequestProblem.NotFound);
        (await State(BookFormat.EBook, id)).Stage.Should().Be(RequestStage.NotRequested);

        _host.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task One_format_can_bring_the_other_unless_the_person_chose()
    {
        const string settings = """{"ebookRequestAddsAudiobook":true}""";

        (await Request(settings: settings)).Select(part => part.Format).Should().Equal(BookFormat.EBook, BookFormat.Audiobook);
        (await _provider.RequestAsync(Server, new ReadingRequest { Id = "ol:OL12W", Formats = [BookFormat.EBook], OnlyTheseFormats = true }, settings, Token)).Should().ContainSingle();
    }

    [Fact]
    public async Task Without_a_way_to_search_the_request_still_counts()
    {
        _host.Answer("cmd=searchBook", "No search methods set, check config");

        (await Request()).Single().IsAccepted.Should().BeTrue();

        _host.Warnings.Should().ContainSingle().Which.Should().Contain("No search methods set").And.NotContain("made-up-key");
    }

    [Fact]
    public async Task Progress_is_told_for_each_format()
    {
        (await State(BookFormat.EBook)).Stage.Should().Be(RequestStage.NotRequested);

        _host.Answer("cmd=getAllBooks&status=Open", $"[{Book("OL12W", "Open", "Snatched")}]")
            .Answer("cmd=getAllBooks&audiostatus=Snatched", $"[{Book("OL12W", "Open", "Snatched")}]")
            .Answer("cmd=getDownloadProgress", """{"Success":true,"Data":[{"BookID":"OL12W","AuxInfo":"eBook","progress":90,"finished":false},{"BookID":"OL12W","AuxInfo":"AudioBook","progress":35,"finished":false}]}""");

        (await State(BookFormat.EBook)).Stage.Should().Be(RequestStage.Available);
        (await State(BookFormat.Audiobook)).Should().BeEquivalentTo(new { Stage = RequestStage.Downloading, Percent = 35 });

        _host.Answer("cmd=getDownloadProgress", """{"Success":false,"Data":"","Error":{"Code":405,"Message":"Unknown command"}}""");
        (await State(BookFormat.Audiobook)).Should().BeEquivalentTo(new { Stage = RequestStage.Downloading, Percent = (int?)null });
    }

    [Fact]
    public async Task The_calendar_lists_wanted_books_with_a_whole_date()
    {
        _host.Answer("cmd=getAllBooks&status=Wanted", $"[{Book("OL12W", "Wanted", "Skipped")},{Book("OL13W", "Wanted", "Skipped", "2026")},{Book("OL14W", "Skipped", "Skipped")}]")
            .Answer("cmd=getAllBooks&audiostatus=Wanted", $"[{Book("77", "Skipped", "Wanted", "2026-01-31")}]");

        var releases = (await _provider.GetUpcomingAsync(Server, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), Token)).Value ?? [];

        releases.Select(release => (release.TitleId, release.Format, release.SubTitle, release.CoverUrl))
            .Should().Equal(("ol:OL12W", BookFormat.EBook, "Ada Example", null), ("ll:77", BookFormat.Audiobook, "Ada Example", null));
    }

    [Fact]
    public async Task A_server_that_is_off_is_not_read_as_not_having_it()
    {
        _host.Throw("/base/api", new HttpRequestException("refused"));

        (await _provider.GetStateAsync(Server, new ReadingRequest { Id = "ol:OL12W" }, Token)).Problem.Should().Be(RequestProblem.Unreachable);
        (await Request()).Single().Problem.Should().Be(RequestProblem.Unreachable);
    }
}

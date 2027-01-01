using System.Net;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.ReadingServers;

namespace Vora.Application.Tests.Plugins.RequestServers;

public sealed class ReadingHistoryProviderTests
{
    private readonly RequestServerTestHost _host = new();
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<IReadOnlyList<ReadTitle>> ReadAsync(ReadingHistoryProviderBase provider)
    {
        var answer = await provider.ReadHistoryAsync(" made-up-key ", Token);
        answer.Message.Should().BeNull();
        return answer.Value!.Titles;
    }

    [Fact]
    public async Task Audiobookshelf_gives_listening_and_reading_and_leaves_podcasts_out()
    {
        _host.Answer("GET /base/api/me", """
            {"mediaProgress":[
              {"libraryItemId":"a","episodeId":null,"duration":3600,"currentTime":900,"isFinished":false,"ebookProgress":null,"lastUpdate":1704067200000,"startedAt":1703980800000,"finishedAt":null},
              {"libraryItemId":"b","duration":0,"currentTime":0,"isFinished":true,"ebookProgress":1,"lastUpdate":1704067200000,"startedAt":1703980800000,"finishedAt":1704067200000},
              {"libraryItemId":"c","currentTime":0,"isFinished":false,"ebookProgress":0},
              {"libraryItemId":"p","episodeId":"e1","currentTime":50,"isFinished":false}]}
            """)
            .Answer("POST /base/api/items/batch/get", """
            {"libraryItems":[
              {"id":"a","mediaType":"book","media":{"duration":3601.5,"audioFiles":[{}],"metadata":{"title":"Salt","authors":[{"name":"Ada Example"}],"asin":"B000TEST01","isbn":null}}},
              {"id":"b","mediaType":"book","media":{"audioFiles":[],"ebookFile":{},"metadata":{"title":"Stone","authorName":"Ada Example","isbn":"9780306406157"}}}]}
            """);

        var titles = await ReadAsync(new AudiobookshelfHistoryProvider(_host, _host));

        titles.Should().HaveCount(2);
        titles[0].Should().BeEquivalentTo(new { Kind = ReadTitleKind.Audiobook, Title = "Salt", Asin = "B000TEST01", PositionSeconds = 900d, LengthSeconds = 3601.5, IsFinished = false });
        titles[1].Should().BeEquivalentTo(new { Kind = ReadTitleKind.Book, Title = "Stone", Isbn = "9780306406157", IsFinished = true, FinishedAt = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), PositionSeconds = (double?)null });
        _host.Sent.Should().OnlyContain(sent => sent.Key == "Bearer made-up-key");
        _host.Sent[1].Json.GetProperty("libraryItemIds").EnumerateArray().Select(id => id.GetString()).Should().Equal("a", "b");
    }

    [Fact]
    public async Task Audiobookshelf_is_not_asked_about_nothing()
    {
        _host.Answer("GET /base/api/me", """{"mediaProgress":[]}""");

        (await ReadAsync(new AudiobookshelfHistoryProvider(_host, _host))).Should().BeEmpty();

        _host.Sent.Should().ContainSingle();
    }

    [Fact]
    public async Task Komga_is_read_page_by_page()
    {
        _host.Answer("POST /base/api/v1/books/list?page=0", """
            {"last":false,"content":[{"name":"Comet 001","url":"/data/Comet 001.cbz","seriesTitle":"Paper Comet","sizeBytes":1234,"oneshot":false,
              "media":{"mediaType":"application/zip","pagesCount":21},
              "metadata":{"title":"Launch","number":"1","isbn":"","authors":[{"name":"Ada Example","role":"writer"},{"name":"Bo Sample","role":"inker"}],"links":[{"label":"CV","url":"https://comicvine.gamespot.com/paper-comet-1/4000-4321/"}]},
              "readProgress":{"page":11,"completed":false,"readDate":"2024-01-01T10:00:00Z","created":"2023-12-31T10:00:00Z"}}]}
            """)
            .Answer("POST /base/api/v1/books/list?page=1", """
            {"last":true,"content":[{"name":"salt","url":"/data/salt.epub","seriesTitle":"salt","sizeBytes":9,"oneshot":true,"media":{"mediaType":"application/epub+zip","pagesCount":100},
              "metadata":{"title":"Salt","number":"1","isbn":"9780306406157","authors":[]},"readProgress":{"page":100,"completed":true,"readDate":"2024-02-01T10:00:00Z"}}]}
            """);

        var titles = await ReadAsync(new KomgaHistoryProvider(_host, _host));

        titles.Should().HaveCount(2);
        titles[0].Should().BeEquivalentTo(new { Kind = ReadTitleKind.Comic, Series = "Paper Comet", Number = "1", ComicVineId = "4321", PageIndex = 10, Progress = 0.5, Size = 1234L, IsFinished = false, FinishedAt = (DateTime?)null });
        titles[0].Authors.Should().Equal("Ada Example");
        titles[1].Should().BeEquivalentTo(new { Kind = ReadTitleKind.Book, Title = "Salt", Series = (string?)null, IsFinished = true, FinishedAt = new DateTime(2024, 2, 1, 10, 0, 0, DateTimeKind.Utc) });
        _host.Sent.Should().OnlyContain(sent => sent.Key == "made-up-key");
    }

    [Fact]
    public async Task Kavita_is_asked_for_started_series_and_then_for_their_chapters()
    {
        _host.Answer("POST /base/api/Series/all-v2", """
            [{"id":1,"name":"Paper Comet","format":1,"pagesRead":30,"userRating":5,"hasUserRated":true},{"id":2,"name":"Salt","format":3,"pagesRead":5,"userRating":4.5,"hasUserRated":true},{"id":3,"name":"Unread","format":1,"pagesRead":0}]
            """)
            .Answer("volumes?seriesId=1", """
            [{"minNumber":-100000,"chapters":[
               {"minNumber":1,"range":"1","isSpecial":false,"titleName":"","pages":20,"pagesRead":20,"lastReadingProgressUtc":"2024-01-01T10:00:00","files":[{"filePath":"/data/Comet 001.cbz","bytes":1234}]},
               {"minNumber":2,"range":"2","isSpecial":false,"pages":20,"pagesRead":10,"lastReadingProgressUtc":"2024-01-02T10:00:00"},
               {"minNumber":3,"range":"3","isSpecial":false,"pages":20,"pagesRead":0}]},
             {"minNumber":4,"chapters":[{"minNumber":-100000,"range":"-100000","isSpecial":false,"pages":200,"pagesRead":50}]}]
            """)
            .Answer("volumes?seriesId=2", """[{"minNumber":-100000,"chapters":[{"minNumber":-100000,"range":"-100000","titleName":"Salt","isbn":"9780306406157","pages":10,"pagesRead":5,"writers":[{"name":"Ada Example"}]}]}]""");

        var titles = await ReadAsync(new KavitaHistoryProvider(_host, _host));

        titles.Should().HaveCount(4);
        titles[0].Should().BeEquivalentTo(new { Kind = ReadTitleKind.Comic, Series = "Paper Comet", Number = "1", Volume = (int?)null, IsFinished = true, Size = 1234L, Rating = (decimal?)null, FinishedAt = new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc) });
        titles[1].Should().BeEquivalentTo(new { Number = "2", PageIndex = 10, Progress = 0.5, IsFinished = false });
        titles[2].Should().BeEquivalentTo(new { Number = (string?)null, Volume = (int?)4, PageIndex = 50 });
        titles[3].Should().BeEquivalentTo(new { Kind = ReadTitleKind.Book, Title = "Salt", Rating = (decimal?)9, Isbn = "9780306406157" });
        _host.Sent.Count(sent => sent.Method == "POST").Should().Be(2);
        _host.Sent.Should().NotContain(sent => sent.Address.Query.Contains("seriesId=3"));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, RequestProblem.KeyRefused, "Komga refused the key. Check that it was copied whole and hasn't expired.")]
    [InlineData(HttpStatusCode.NotFound, RequestProblem.UnexpectedAnswer, "Komga has no such page. Its address in Vora may be wrong, or its version too old.")]
    public async Task A_refusal_says_what_to_do_and_never_shows_the_key(HttpStatusCode status, RequestProblem problem, string message)
    {
        _host.Answer("books/list", "{}", status);

        var answer = await new KomgaHistoryProvider(_host, _host).ReadHistoryAsync("made-up-key", Token);

        answer.Should().BeEquivalentTo(new { Value = (ReadingHistory?)null, Problem = problem, Message = message });
    }

    [Theory]
    [InlineData("")]
    [InlineData("two words")]
    [InlineData("line\r\nX-Other: 1")]
    public async Task Something_that_cannot_be_a_key_is_not_sent(string key)
    {
        (await new KomgaHistoryProvider(_host, _host).ReadHistoryAsync(key, Token)).Problem.Should().Be(RequestProblem.KeyRefused);

        _host.Sent.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("file:///etc/passwd")]
    [InlineData("komga")]
    public async Task Without_a_usable_address_a_server_is_not_offered(string? address)
    {
        _host.Address = address;
        var provider = new KomgaHistoryProvider(_host, _host);

        (await provider.IsConfiguredAsync()).Should().BeFalse();
        (await provider.ReadHistoryAsync("made-up-key", Token)).Value.Should().BeNull();
        _host.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task The_connection_test_needs_no_key_and_knows_each_server()
    {
        _host.Answer("GET /base/status", """{"app":"audiobookshelf","isInit":true}""").Answer("GET /base/api/v1/claim", """{"isClaimed":true}""").Answer("GET /base/api/Admin/exists", "true");
        var settings = new Dictionary<string, string> { ["server_address"] = "http://books.test:1234/base" };

        (await new AudiobookshelfHistoryProvider(_host, _host).TestConnectionAsync(settings, Token)).Success.Should().BeTrue();
        (await new KomgaHistoryProvider(_host, _host).TestConnectionAsync(settings, Token)).Success.Should().BeTrue();
        (await new KavitaHistoryProvider(_host, _host).TestConnectionAsync(settings, Token)).Success.Should().BeTrue();
        _host.Answer("GET /base/api/v1/claim", """{"other":1}""");
        (await new KomgaHistoryProvider(_host, _host).TestConnectionAsync(settings, Token)).Success.Should().BeFalse();
        _host.Sent.Should().OnlyContain(sent => sent.Key == null);
    }
}

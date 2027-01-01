using System.Net;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.Audnexus;

namespace Vora.Application.Tests.Plugins.Catalog;

public sealed class AudnexusBookProviderTests
{
    private const string Book = """
        {"asin":"B0038GOF7C","title":"Moby Dick","subtitle":"The Whale","authors":[{"asin":"B000AQ29JY","name":"Herman Melville"}],"narrators":[{"name":"William Hootkins"}],
         "genres":[{"asin":"18574426011","name":"Literature & Fiction","type":"genre"},{"asin":"18574449011","name":"Classics","type":"tag"}],"tags":[{"tagId":"1","name":"Classics","type":"tag"}],
         "description":"Short…","summary":"<p>\"Call me Ishmael.\" <i>The Pequod</i> sails.</p>","formatType":"unabridged","image":"https://m.media-amazon.com/images/I/a.jpg","isAdult":false,"isbn":"9780142437247","language":"english",
         "publisherName":"Naxos AudioBooks","rating":"4.5","ratings":{"value":"4.5","numRatings":5223},"region":"us","releaseDate":"2004-12-26T00:00:00.000Z","runtimeLengthMin":1489,"seriesPrimary":{"asin":"B00SERIES1","name":"Sea Tales","position":"Book 1.5"}}
        """;

    private readonly CatalogTestHost _host = new();
    private readonly AudnexusBookProvider _provider;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public AudnexusBookProviderTests()
    {
        _provider = new AudnexusBookProvider(_host, _host, _host.Logger<AudnexusBookProvider>(), _host.Gate());
    }

    [Fact]
    public async Task An_asin_gives_the_whole_audiobook_in_one_request()
    {
        _host.Answer("/books/B0038GOF7C", Book);

        var book = (await _provider.FindBookAsync(new BookQuery { Asin = "b0038gof7c" }, Token)).Value!;

        book.Asin.Should().Be("B0038GOF7C");
        book.Authors.Should().Equal(new BookPerson("Herman Melville", "B000AQ29JY"));
        book.Narrators.Should().Equal(new BookPerson("William Hootkins"));
        book.Series.Should().Equal(new BookSeriesPlace("Sea Tales", "1.5", "B00SERIES1"));
        book.Description.Should().Be("\"Call me Ishmael.\" The Pequod sails.");
        book.Genres.Should().Equal("Literature & Fiction");
        book.Tags.Should().Equal("Classics");
        book.Duration.Should().Be(TimeSpan.FromMinutes(1489));
        book.IsAbridged.Should().BeFalse();
        book.IsAdult.Should().BeFalse();
        book.Rating.Should().Be(4.5);
        book.RatingCount.Should().Be(5223);
        book.PublishedOn.Should().Be(new DateOnly(2004, 12, 26));
        _host.Requests.Should().ContainSingle().Which.Query.Should().Be("?region=us");
    }

    [Fact]
    public async Task The_librarys_region_wins_over_the_plugins()
    {
        _host.Settings["region"] = "uk";
        await _provider.FindBookAsync(new BookQuery { Asin = "B0038GOF7C" }, Token);
        await _provider.FindBookAsync(new BookQuery { Asin = "B0038GOF7C", Region = "DE" }, Token);

        _host.Requests.Select(r => r.Query).Should().Equal("?region=uk", "?region=de");
    }

    [Fact]
    public async Task An_asin_the_region_lacks_falls_back_to_the_title()
    {
        _host.Answer("/books/B000000000", """{"error":{"code":"REGION_UNAVAILABLE"}}""", HttpStatusCode.NotFound).Answer("/books/search", $"[{Book}]");

        (await _provider.FindBookAsync(new BookQuery { Asin = "B000000000", Title = "Moby Dick", Author = "Herman Melville" }, Token)).Value!.Asin.Should().Be("B0038GOF7C");
    }

    [Fact]
    public async Task Chapters_come_with_their_times()
    {
        _host.Answer("/chapters", """{"asin":"B0038GOF7C","brandIntroDurationMs":3970,"brandOutroDurationMs":4945,"isAccurate":true,"runtimeLengthMs":1000129,"chapters":[{"lengthMs":13970,"startOffsetMs":0,"title":"Opening Credits"},{"lengthMs":986159,"startOffsetMs":13970,"title":"Chapter 1: Loomings"}]}""");

        var chapters = (await _provider.GetChaptersAsync("B0038GOF7C", cancellationToken: Token)).Value!;

        chapters.IsAccurate.Should().BeTrue();
        chapters.BrandIntro.Should().Be(TimeSpan.FromMilliseconds(3970));
        chapters.Chapters[1].Should().Be(new BookChapter("Chapter 1: Loomings", TimeSpan.FromMilliseconds(13970), TimeSpan.FromMilliseconds(986159)));
    }

    [Fact]
    public async Task A_malformed_asin_makes_no_call()
    {
        (await _provider.GetChaptersAsync("../x", cancellationToken: Token)).Status.Should().Be(CatalogStatus.NotFound);
        _host.Requests.Should().BeEmpty();
    }
}

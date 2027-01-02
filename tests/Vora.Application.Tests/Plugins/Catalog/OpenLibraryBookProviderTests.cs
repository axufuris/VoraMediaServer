using System.Net;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.OpenLibrary;

namespace Vora.Application.Tests.Plugins.Catalog;

public sealed class OpenLibraryBookProviderTests
{
    private const string Search = """
        {"numFound":2,"docs":[
          {"key":"/works/OL102749W","title":"Moby Dick","author_name":["Herman Melville"],"author_key":["OL29497A"],"first_publish_year":1851,"cover_i":10544254,"number_of_pages_median":452,"ratings_average":3.9558823,"ratings_count":204,"series_key":["OL1L"],"series_name":["Sea Tales"],"series_position":["2"]},
          {"key":"/works/OL2W","title":"Moby Dick Explained","author_name":["A. Critic"],"author_key":["OL3A"]}]}
        """;
    private const string Work = """
        {"key":"/works/OL102749W","type":{"key":"/type/work"},"title":"Moby Dick","covers":[-1,8229204],"subjects":["Whaling","nyt:hardcover=1900","great_books","Sea stories","whaling"],
         "description":{"type":"/type/text","value":"A *whale*. ([source][1])\r\n\r\n[1]: https://x.test"}}
        """;
    private const string Edition = """
        {"key":"/books/OL3704476M","type":{"key":"/type/edition"},"title":"Moby-Dick","subtitle":"Or, the Whale","publish_date":"October 3, 2003","publishers":["Penguin Books"],"covers":[15339710],"languages":[{"key":"/languages/eng"}],"works":[{"key":"/works/OL102749W"}],"isbn_10":["0142437247"],"isbn_13":["9780142437247"],"number_of_pages":720}
        """;

    private readonly CatalogTestHost _host = new();
    private readonly OpenLibraryBookProvider _provider;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public OpenLibraryBookProviderTests()
    {
        _provider = new OpenLibraryBookProvider(_host, _host, _host.Logger<OpenLibraryBookProvider>(), _host.Gate());
        _host.Answer("search.json", Search).Answer("/works/OL102749W.json", Work).Answer("/isbn/9780142437247.json", Edition);
    }

    [Fact]
    public async Task An_isbn_finds_the_edition_and_its_work()
    {
        var book = (await _provider.FindBookAsync(new BookQuery { Isbn = "978-0-14-243724-7", Title = "Moby-Dick" }, Token)).Value!;

        book.ProviderId.Should().Be("OL102749W");
        book.EditionId.Should().Be("OL3704476M");
        book.Title.Should().Be("Moby-Dick");
        book.Subtitle.Should().Be("Or, the Whale");
        book.Authors.Should().Equal(new BookPerson("Herman Melville", "OL29497A"));
        book.Series.Should().Equal(new BookSeriesPlace("Sea Tales", "2", "OL1L"));
        book.Description.Should().Be("A whale.");
        book.Publisher.Should().Be("Penguin Books");
        book.PublishedOn.Should().Be(new DateOnly(2003, 10, 3));
        book.FirstPublishedYear.Should().Be(1851);
        book.Language.Should().Be("eng");
        book.Isbns.Should().Equal("9780142437247", "0142437247");
        book.PageCount.Should().Be(720);
        book.Rating.Should().Be(3.96);
        book.Tags.Should().Equal("Whaling", "Sea stories");
        book.CoverUrl.Should().Be("https://covers.openlibrary.org/b/id/15339710-L.jpg");
        book.PageUrl.Should().Be("https://openlibrary.org/works/OL102749W");
    }

    [Fact]
    public async Task An_isbn_of_some_other_book_gives_way_to_the_title()
    {
        _host.Answer("/isbn/", """{"key":"/books/OL9M","title":"Gardening","works":[{"key":"/works/OL9W"}]}""")
            .Answer("/works/OL9W.json", """{"key":"/works/OL9W","title":"Gardening"}""")
            .Answer("OL9W&limit", """{"docs":[{"key":"/works/OL9W","title":"Gardening","author_name":["G. Green"]}]}""");

        var book = (await _provider.FindBookAsync(new BookQuery { Isbn = "9780142437247", Title = "Moby Dick", Author = "Melville, Herman" }, Token)).Value!;

        book.ProviderId.Should().Be("OL102749W");
        book.EditionId.Should().BeNull();
    }

    [Fact]
    public async Task An_isbn_of_another_book_by_the_same_author_gives_way_to_the_title_and_is_kept_when_the_title_finds_nothing()
    {
        _host.Answer("/isbn/", """{"key":"/books/OL9M","title":"Typee","works":[{"key":"/works/OL9W"}]}""")
            .Answer("/works/OL9W.json", """{"key":"/works/OL9W","title":"Typee"}""")
            .Answer("OL9W&limit", """{"docs":[{"key":"/works/OL9W","title":"Typee","author_name":["Herman Melville"]}]}""");
        var query = new BookQuery { Isbn = "9780142437247", Title = "Moby Dick", Author = "Herman Melville" };

        (await _provider.FindBookAsync(query, Token)).Value!.ProviderId.Should().Be("OL102749W");

        _host.Answer("title=", """{"docs":[]}""");
        (await _provider.FindBookAsync(query, Token)).Value!.ProviderId.Should().Be("OL9W");
    }

    [Fact]
    public async Task A_title_and_author_take_two_requests()
    {
        var answer = await _provider.FindBookAsync(new BookQuery { Title = "Moby Dick", Author = "Herman Melville" }, Token);

        answer.Value!.PageCount.Should().Be(452);
        _host.Requests.Should().HaveCount(2);
        _host.Requests[0].Query.Should().Contain("title=moby%20dick").And.Contain("author=Herman%20Melville");
    }

    [Fact]
    public async Task A_title_with_a_subtitle_is_tried_again_without_it()
    {
        _host.Answer("search.json", """{"docs":[]}""").Answer("title=moby%20dick&", Search);

        (await _provider.FindBookAsync(new BookQuery { Title = "Moby Dick: Or, the Whale", Author = "Herman Melville" }, Token)).Value!.ProviderId.Should().Be("OL102749W");
    }

    [Fact]
    public async Task A_book_known_by_another_title_is_found_through_its_editions()
    {
        _host.Answer("title=the%20whale&", """{"docs":[{"key":"/works/OL5W","title":"The Whale","author_name":["Herman Melville"],"ratings_count":1}]}""")
            .Answer("title=whale&", """{"docs":[{"key":"/works/OL5W","title":"The Whale","author_name":["Herman Melville"],"ratings_count":1}]}""")
            .Answer("edition.title", """
                {"docs":[
                  {"key":"/works/OL8W","title":"Collected Tales","author_name":["Herman Melville"],"ratings_count":30,"editions":{"docs":[{"key":"/books/OL1M","title":"The Whale and Others"}]}},
                  {"key":"/works/OL9W","title":"Whales","author_name":["A. Critic"],"ratings_count":900,"editions":{"docs":[{"key":"/books/OL2M","title":"The Whale"}]}},
                  {"key":"/works/OL102749W","title":"Moby Dick","author_name":["Herman Melville"],"author_key":["OL29497A"],"ratings_count":204,"editions":{"docs":[{"key":"/books/OL3M","title":"The Whale"}]}}]}
                """);

        var book = (await _provider.FindBookAsync(new BookQuery { Title = "The Whale (Full-Cast Edition)", Author = "H. Melville" }, Token)).Value;

        book.Should().NotBeNull();
        book?.ProviderId.Should().Be("OL102749W");
    }

    [Fact]
    public async Task A_little_known_book_keeps_its_own_match_when_no_other_title_fits()
    {
        _host.Answer("title=quiet", """{"docs":[{"key":"/works/OL102749W","title":"Quiet Book","author_name":["Herman Melville"]}]}""").Answer("edition.title", """{"docs":[]}""");

        (await _provider.FindBookAsync(new BookQuery { Title = "Quiet Book", Author = "Herman Melville" }, Token)).Value?.ProviderId.Should().Be("OL102749W");
    }

    [Fact]
    public async Task A_different_author_is_no_match()
    {
        (await _provider.FindBookAsync(new BookQuery { Title = "Moby Dick", Author = "Jane Austen" }, Token)).Status.Should().Be(CatalogStatus.NotFound);
    }

    [Fact]
    public async Task A_merged_work_is_followed_to_the_one_that_replaced_it()
    {
        _host.Answer("/works/OL7W.json", """{"key":"/works/OL7W","type":{"key":"/type/redirect"},"location":"/works/OL102749W"}""");

        (await _provider.FindBookAsync(new BookQuery { ProviderId = "OL7W" }, Token)).Value!.ProviderId.Should().Be("OL102749W");
    }

    [Fact]
    public async Task An_id_that_is_not_an_open_library_id_makes_no_call()
    {
        (await _provider.FindBookAsync(new BookQuery { ProviderId = "../admin" }, Token)).Status.Should().Be(CatalogStatus.NotFound);
        (await _provider.GetAuthorAsync("OL1W", cancellationToken: Token)).Status.Should().Be(CatalogStatus.NotFound);
        _host.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task An_outage_is_not_reported_as_an_unknown_book()
    {
        _host.Answer("/isbn/", "", HttpStatusCode.ServiceUnavailable);

        (await _provider.FindBookAsync(new BookQuery { Isbn = "9780142437247", Title = "Moby Dick", Author = "Herman Melville" }, Token)).Status.Should().Be(CatalogStatus.Unavailable);
    }

    [Fact]
    public async Task An_author_has_a_biography_dates_and_a_photo()
    {
        _host.Answer("/authors/OL29497A.json", """{"key":"/authors/OL29497A","type":{"key":"/type/author"},"name":"Herman Melville","bio":"A novelist.","birth_date":"1 August 1819","death_date":"28 September 1891","photos":[-1,14421162],"alternate_names":["H. Melville"]}""");

        var author = (await _provider.GetAuthorAsync("OL29497A", cancellationToken: Token)).Value!;

        author.Should().BeEquivalentTo(new { Name = "Herman Melville", Biography = "A novelist.", Born = "1 August 1819", Died = "28 September 1891", ImageUrl = "https://covers.openlibrary.org/a/id/14421162-L.jpg" });
        author.OtherNames.Should().Equal("H. Melville");
    }
}

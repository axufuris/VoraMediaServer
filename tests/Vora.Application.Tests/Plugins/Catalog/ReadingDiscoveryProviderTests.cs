using System.Net;
using Microsoft.Extensions.Caching.Memory;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.AniList;
using Vora.Plugins.Providers.Catalog;
using Vora.Plugins.Providers.LibriVox;
using Vora.Plugins.Providers.OpenLibrary;

namespace Vora.Application.Tests.Plugins.Catalog;

public sealed class ReadingDiscoveryProviderTests : IDisposable
{
    private readonly CatalogTestHost _host = new();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 10_000_000 });
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _cache.Dispose();

    private OpenLibraryDiscoveryProvider Books() => new(_host, _host, _cache, _host.Logger<OpenLibraryBookProvider>(), _host.Gate(), _host.Time);
    private LibriVoxDiscoveryProvider Recordings() => new(_host, _host, _cache, _host.Logger<LibriVoxDiscoveryProvider>(), _host.Gate());
    private AniListDiscoveryProvider Manga() => new(_host, _host, _cache, _host.Logger<AniListDiscoveryProvider>(), _host.Gate());

    [Fact]
    public async Task Trending_books_are_read_once_a_day()
    {
        _host.Answer("trending/daily.json", """{"works":[{"key":"/works/OL1W","title":"Harbour","author_name":["Ada Example"],"author_key":["OL1A"],"cover_i":5,"first_publish_year":1999},{"key":"/works/OL1W","title":"Harbour"},{"title":"No key"}]}""");
        var provider = Books();

        var books = (await provider.GetRowItemsAsync("openlibrary_trending", 1, Token)).ToList();
        await provider.GetRowItemsAsync("openlibrary_trending", 1, Token);

        var book = books.Should().ContainSingle().Subject;
        book.Should().BeEquivalentTo(new { ExternalId = "OL1W", ProviderId = OpenLibraryDiscoveryProvider.PluginId, Type = "EBook", Title = "Harbour", Year = 1999 });
        book.Authors.Should().ContainSingle().Which.Should().Be(new Vora.Plugins.Dtos.DiscoveryCreatorDto("Ada Example", "OL1A"));
        _host.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task A_row_left_before_it_answers_is_still_kept_for_the_next_visit()
    {
        var shelf = new CatalogShelf("made_up", "Made Up", _cache);
        var answer = new TaskCompletionSource<CatalogAnswer<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var visit = new CancellationTokenSource();

        var left = shelf.GetAsync("row", _ => answer.Task, visit.Token);
        var next = shelf.GetAsync<string>("row", _ => throw new InvalidOperationException("Asked twice"), Token);
        await visit.CancelAsync();
        await FluentActions.Awaiting(() => left).Should().ThrowAsync<OperationCanceledException>();
        answer.SetResult(CatalogAnswer<string>.Found("Harbour"));

        (await next).Should().Be("Harbour");
    }

    [Fact]
    public async Task New_books_ask_for_this_year_and_last_in_the_servers_language()
    {
        _host.Answer("search.json", """{"docs":[]}""");

        await Books().GetRowItemsAsync("openlibrary_new", 2, Token);

        var address = Uri.UnescapeDataString(_host.Requests.Single().AbsoluteUri);
        address.Should().Contain("language:eng").And.Contain("first_publish_year:[2025 TO 2026]").And.Contain("page=2");
    }

    [Fact]
    public async Task An_unknown_row_or_type_asks_nothing()
    {
        (await Books().GetRowItemsAsync("nope", 1, Token)).Should().BeEmpty();
        (await Books().GetItemDetailsAsync("OL1W", "Movie", Token)).Should().BeNull();
        (await Recordings().GetRowItemsAsync("nope", 1, Token)).Should().BeEmpty();
        (await Recordings().GetItemDetailsAsync("../users", "Audiobook", Token)).Should().BeNull();
        (await Manga().GetRowItemsAsync("nope", 1, Token)).Should().BeEmpty();
        (await Manga().GetItemDetailsAsync("abc", "Comic", Token)).Should().BeNull();
        _host.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task A_service_that_is_down_is_said_in_words_and_asked_again()
    {
        _host.Answer("trending", "{}", HttpStatusCode.InternalServerError);
        var provider = Books();
        var failing = () => provider.GetRowItemsAsync("openlibrary_trending", 1, Token);

        (await failing.Should().ThrowAsync<HttpRequestException>()).WithMessage("Open Library can't be reached*");

        _host.Answer("trending", """{"works":[{"key":"/works/OL1W","title":"Harbour"}]}""");
        (await provider.GetRowItemsAsync("openlibrary_trending", 1, Token)).Should().ContainSingle();
    }

    [Fact]
    public async Task A_provider_switched_off_offers_nothing()
    {
        _host.Settings["is_enabled"] = "false";

        (await Books().IsConfiguredAsync(Token)).Should().BeFalse();
        (await Books().GetAvailableRowsAsync(Token)).Should().BeEmpty();
        (await Recordings().GetAvailableRowsAsync(Token)).Should().BeEmpty();
        (await Manga().GetAvailableRowsAsync(Token)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_row_lists_one_recording_of_each_book_without_its_version_note()
    {
        _host.Answer("advancedsearch.php", """{"response":{"docs":[{"identifier":"harbour_librivox","title":"Harbour (version 2)","creator":["Ada Example","Bo Sample"]},{"identifier":"harbour_2","title":"Harbour, by Ada Example (version 3)","creator":["Ada Example"]},{"identifier":"bad/../id","title":"Bad"}]}}""");

        var book = (await Recordings().GetRowItemsAsync("librivox_mystery", 1, Token)).Should().ContainSingle().Subject;

        book.Title.Should().Be("Harbour");
        book.Type.Should().Be("Audiobook");
        book.PosterUrl.Should().Be("https://archive.org/services/img/harbour_librivox");
        book.Authors.Select(author => author.Name).Should().Equal("Ada Example", "Bo Sample");
        Uri.UnescapeDataString(_host.Requests.Single().AbsoluteUri).Should().Contain("subject:(mystery)").And.Contain("language:(eng OR english)");
    }

    [Theory]
    [InlineData("04:05:30", 245)]
    [InlineData("16:31.09", 991)]
    [InlineData("soon", null)]
    public async Task A_recording_has_its_cover_length_and_blurb(string runtime, int? minutes)
    {
        _host.Answer("metadata/harbour", $$"""{"metadata":{"title":"Harbour","creator":"Ada Example","collection":["librivoxaudio"],"subject":["librivox","Mystery","mystery"],"runtime":"{{runtime}}","description":"<p>A lighthouse.</p><p>For further information, see the catalogue.</p>"},"files":[{"name":"a.mp3","format":"VBR MP3"},{"name":"cover 1.jpg","format":"JPEG"}]}""");

        var book = await Recordings().GetItemDetailsAsync("harbour", "Audiobook", Token);

        book.Should().BeEquivalentTo(new { Title = "Harbour", Overview = "A lighthouse.", RuntimeMinutes = minutes, PosterUrl = "https://archive.org/download/harbour/cover%201.jpg", SourceName = "LibriVox" });
        book?.Genres.Should().Equal("Mystery");
    }

    [Fact]
    public async Task Something_else_on_the_archive_is_not_a_recording()
    {
        _host.Answer("metadata/film", """{"metadata":{"title":"Film","collection":["movies"]}}""");

        (await Recordings().GetItemDetailsAsync("film", "Audiobook", Token)).Should().BeNull();
    }

    [Fact]
    public async Task Manga_keep_only_the_people_who_made_them()
    {
        _host.Answer("graphql.anilist.co", """{"data":{"Page":{"media":[{"id":7,"title":{"romaji":"Minato","english":null},"startDate":{"year":2011},"coverImage":{"large":"https://img.test/7.jpg"},"staff":{"edges":[{"role":"Story & Art","node":{"id":3,"name":{"full":"Ada Example"}}},{"role":"Translator","node":{"id":4,"name":{"full":"Bo Sample"}}}]}},{"id":8,"title":{}}]}}}""");

        var comic = (await Manga().SearchAsync("minato", Token)).Should().ContainSingle().Subject;

        comic.Should().BeEquivalentTo(new { ExternalId = "7", Title = "Minato", Type = "Comic", Year = 2011, PosterUrl = "https://img.test/7.jpg" });
        comic.Authors.Should().ContainSingle().Which.ExternalId.Should().Be("3");
    }

    [Fact]
    public async Task A_manga_page_has_its_score_out_of_ten()
    {
        _host.Answer("graphql.anilist.co", """{"data":{"Media":{"id":7,"title":{"english":"Harbour"},"description":"<i>Boats</i>","genres":["Drama"],"averageScore":84,"siteUrl":"https://anilist.co/manga/7"}}}""");

        var comic = await Manga().GetItemDetailsAsync("7", "Comic", Token);

        comic.Should().BeEquivalentTo(new { Title = "Harbour", Overview = "Boats", Rating = 8.4m, SourceUrl = "https://anilist.co/manga/7" });
    }
}

using Microsoft.Extensions.Caching.Memory;
using Vora.Application.Books.Details;
using Vora.Application.Comics.Details;
using Vora.Application.Requests;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Requests;

public sealed class ComicIssueListingsTests : IDisposable
{
    private static readonly RequestServerConnection Server = new("http://comics.test", "made-up");
    private readonly IReadingRequestProvider _plugin = Substitute.For<IReadingRequestProvider>();
    private readonly IComicMetadataProvider _catalog = Substitute.For<IComicMetadataProvider>();
    private readonly IComicDetailsRepository _comics = Substitute.For<IComicDetailsRepository>();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly ComicIssueListings _listings;
    private readonly ComicRunToComplete _run = new(Guid.NewGuid(), "Harbor Watch", null, 2016, []);

    public ComicIssueListingsTests()
    {
        _listings = new ComicIssueListings(_comics, [_catalog], _cache);
        _plugin.Id.Returns("made_up_comics");
        _plugin.GetIssuesAsync(Server, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(RequestAnswer<IReadOnlyList<RequestIssue>>.Failed(RequestProblem.NotFound, "Not there"));
        Finds(new RequestTitle { Id = "1", Title = "Harbor Watch", Year = 2020 }, new RequestTitle { Id = "2", Title = "The Harbor Watch", Year = 2016 });
        _catalog.Id.Returns("made_up_catalog");
        _catalog.IsConfiguredAsync(Arg.Any<CancellationToken>()).Returns(true);
        _catalog.GetSeriesIssuesAsync("77", Arg.Any<CancellationToken>()).Returns(CatalogAnswer<IReadOnlyList<ComicIssueSummary>>.Found([new ComicIssueSummary { ProviderId = "9", Number = "3" }]));
    }

    public void Dispose() => _cache.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private void Finds(params RequestTitle[] titles) =>
        _plugin.FindTitlesAsync(Server, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(RequestAnswer<IReadOnlyList<RequestTitle>>.Of(titles));

    private Task<ComicIssueListing> GetAsync(ComicRunToComplete? run = null) => _listings.GetAsync(run ?? _run, _plugin, Server, Token);

    [Fact]
    public async Task The_request_apps_own_list_comes_first_for_the_run_of_that_year()
    {
        _plugin.GetIssuesAsync(Server, "2", Arg.Any<CancellationToken>()).Returns(RequestAnswer<IReadOnlyList<RequestIssue>>.Of([new RequestIssue { Number = "1", IsWanted = true }]));

        var listing = await GetAsync();
        await GetAsync();

        listing.RunId.Should().Be("2");
        listing.Issues.Should().ContainSingle().Which.IsWanted.Should().BeTrue();
        await _plugin.Received(1).FindTitlesAsync(Server, "Harbor Watch", Arg.Any<CancellationToken>());
        await _comics.DidNotReceiveWithAnyArgs().GetRunAsync(default, Token);
    }

    [Fact]
    public async Task A_run_it_lacks_is_listed_by_the_source_the_library_matched()
    {
        _comics.GetRunAsync(_run.Id, Arg.Any<CancellationToken>()).Returns(new ComicRunToLookUp
        {
            Id = _run.Id, LibraryId = Guid.NewGuid(), SeriesId = Guid.NewGuid(), SeriesTitle = "Harbor Watch",
            Links = [new KnownCatalogLink("made_up_catalog", "77", null, [], DateTime.UtcNow)]
        });

        (await GetAsync(_run with { ComicVineId = "5" })).Issues.Should().ContainSingle().Which.Number.Should().Be("3");
        (await GetAsync(_run with { ComicVineId = "5" })).Issues.Should().ContainSingle();

        await _catalog.Received(1).GetSeriesIssuesAsync("77", Arg.Any<CancellationToken>());
        await _plugin.DidNotReceiveWithAnyArgs().FindTitlesAsync(Server, "", Token);
    }

    [Fact]
    public async Task Two_runs_of_the_same_year_are_never_guessed_between()
    {
        Finds(new RequestTitle { Id = "1", Title = "Harbor Watch", Year = 2016 }, new RequestTitle { Id = "2", Title = "Harbor Watch", Year = 2016 });

        (await GetAsync()).RunId.Should().BeNull();
        (await GetAsync(_run with { Year = null })).RunId.Should().BeNull();
    }

    [Fact]
    public async Task A_request_app_that_does_not_answer_says_so()
    {
        _plugin.GetIssuesAsync(Server, "2", Arg.Any<CancellationToken>()).Returns(RequestAnswer<IReadOnlyList<RequestIssue>>.Failed(RequestProblem.Unreachable, "No answer"));

        (await GetAsync()).Message.Should().Be("No answer");
    }
}

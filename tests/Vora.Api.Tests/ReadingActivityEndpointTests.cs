using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using NSubstitute;
using Vora.Api.Extensions;
using Vora.Api.Tests.Infra;
using Vora.Application.Books;
using Vora.Application.Books.Activity;
using Vora.Application.Books.Stats;
using Vora.Application.Books.ViewModels;
using Vora.Application.Comics;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Media;

namespace Vora.Api.Tests;

public class ReadingActivityEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private readonly IReadingActivity _activity = Substitute.For<IReadingActivity>();
    private readonly IReadingNowManager _now = Substitute.For<IReadingNowManager>();
    private readonly IReaderErrorManager _errors = Substitute.For<IReaderErrorManager>();
    private readonly IReadingManager _reading = Substitute.For<IReadingManager>();
    private readonly IComicReadingManager _comics = Substitute.For<IComicReadingManager>();
    private readonly Guid _profile = Guid.NewGuid();
    private readonly Guid _item = Guid.NewGuid();

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private HttpClient CreateClient(bool isAdmin = false)
    {
        var client = factory.SharedServer(stubs => stubs.Replace(_activity).Replace(_now).Replace(_errors).Replace(_reading).Replace(_comics)).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), _profile, isAdmin));
        client.DefaultRequestHeaders.Add("X-Vora-Device-Id", "d1");
        client.DefaultRequestHeaders.Add("X-Vora-Client", "Vora for Android");
        client.DefaultRequestHeaders.Add("X-Vora-Device", "Tablet");
        return client;
    }

    [Fact]
    public async Task Only_an_admin_sees_who_is_reading()
    {
        _now.ListAsync(Arg.Any<CancellationToken>()).Returns([new ReadingNowVM { Title = "Salt", Kind = ReadingKind.EBook }]);

        (await CreateClient(isAdmin: true).GetFromJsonAsync<List<ReadingNowVM>>("/api/reading/now", Json, Token)).Should().ContainSingle().Which.Title.Should().Be("Salt");
        using var refused = await CreateClient().GetAsync("/api/reading/now", Token);
        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Every_saved_place_says_what_is_read_where_and_how()
    {
        _reading.SavePlaceAsync(_profile, _item, Arg.Any<ReadingUpdate>(), Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(new ReadingStateVM());
        _reading.SaveProgressAsync(_profile, _item, Arg.Any<ListeningUpdate>(), Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(new ReadingStateVM { PositionSeconds = 90, PlaybackSpeed = 1.5, Progress = 0.3 });
        _comics.SavePlaceAsync(_profile, _item, Arg.Any<ComicPlaceUpdate>(), Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(new ComicReadingStateVM { Progress = 0.2 });
        var client = CreateClient();

        foreach (var (route, body) in new (string, object)[]
        {
            ($"/api/books/{_item}/progress", new { locator = """{"href":"a.xhtml","locations":{"position":7}}""", progress = 0.4, secondsAgo = 9 }),
            ($"/api/books/{_item}/progress", new { positionSeconds = 90, playbackSpeed = 1.5 }),
            ($"/api/comics/issues/{_item}/progress", new { pageIndex = 3, voice = "Iris" })
        })
        {
            using var saved = await client.PostAsJsonAsync(route, body, Token);
            saved.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var moment = new ReadingMoment { ProfileId = _profile, ItemId = _item, Kind = ReadingKind.EBook, Device = new ReadingDevice("d1", "Vora for Android", "Tablet") };
        _activity.Received(1).Note(moment with { Progress = 0.4, Place = new EbookPlaceSummary("a.xhtml", null, 7, null) }, 9);
        _activity.Received(1).Note(moment with { Kind = ReadingKind.Audiobook, Progress = 0.3, PositionSeconds = 90, PlaybackSpeed = 1.5 }, null);
        _activity.Received(1).Note(moment with { Kind = ReadingKind.Comic, Progress = 0.2, PageIndex = 3, Voice = "Iris" }, null);
    }

    [Fact]
    public async Task A_place_in_a_title_the_profile_may_not_open_is_not_shown_to_anyone()
    {
        using var saved = await CreateClient().PostAsJsonAsync($"/api/comics/issues/{_item}/progress", new { pageIndex = 3 }, Token);

        saved.StatusCode.Should().Be(HttpStatusCode.NotFound);
        _activity.DidNotReceiveWithAnyArgs().Note(default!, default);
    }

    [Fact]
    public async Task A_reader_reports_a_problem_until_it_reports_too_many()
    {
        _errors.ReportAsync(default, default!, default!, default!, Arg.Any<CancellationToken>()).ReturnsForAnyArgs(true, false);
        var client = CreateClient();

        using var first = await client.PostAsJsonAsync("/api/reading/errors", new { kind = "page", message = "No picture", itemId = _item, position = "page 4", version = "1.7.0" }, Token);
        using var second = await client.PostAsJsonAsync("/api/reading/errors", new { kind = "page" }, Token);

        first.StatusCode.Should().Be(HttpStatusCode.NoContent);
        second.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        await _errors.Received(1).ReportAsync(
            _profile, new ReadingDevice("d1", "Vora for Android", "Tablet"), Arg.Is<ReaderErrorDto>(e => e.ItemId == _item && e.Position == "page 4" && e.Version == "1.7.0"), Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void The_limit_holds_for_a_device_and_for_a_profile_that_makes_up_devices()
    {
        using var limiter = new ReaderErrorLimiter();

        Enumerable.Range(0, 10).Count(_ => limiter.Allows(_profile, "d1")).Should().Be(ReaderErrorLimiter.PerDevice);
        limiter.Allows(Guid.NewGuid(), "d1").Should().BeTrue();
        Enumerable.Range(0, 100).Count(n => limiter.Allows(_profile, $"made up {n}")).Should().BeLessThan(ReaderErrorLimiter.PerProfile);
    }
}

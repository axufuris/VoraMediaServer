using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Integrations;

namespace Vora.Application.Tests.Integrations;

public class AddedTitleAnnouncerTests
{
    private readonly IPublicMediaQueries _queries = Substitute.For<IPublicMediaQueries>();
    private readonly IOutgoingWebhookPublisher _publisher = Substitute.For<IOutgoingWebhookPublisher>();
    private readonly AddedTitleAnnouncer _announcer;
    private readonly Guid _library = Guid.NewGuid();

    public AddedTitleAnnouncerTests()
    {
        _announcer = new AddedTitleAnnouncer(_queries, _publisher, new MemoryCache(new MemoryCacheOptions()), TimeProvider.System, NullLogger<AddedTitleAnnouncer>.Instance);
    }

    private void Added(params AddedTitle[] titles) =>
        _queries.AddedSinceAsync(_library, Arg.Any<DateTime>(), Arg.Any<Guid?>()).Returns(new AddedTitles(titles, []));

    [Fact]
    public void A_new_show_is_announced_once_not_its_seasons_and_episodes()
    {
        var show = Guid.NewGuid();
        var season = Guid.NewGuid();
        var titles = new List<AddedTitle>
        {
            new(show, ApiMediaType.TvShow, null, null),
            new(season, ApiMediaType.Season, null, show),
            new(Guid.NewGuid(), ApiMediaType.Episode, season, show),
            new(Guid.NewGuid(), ApiMediaType.Episode, season, show)
        };

        AddedTitleAnnouncer.TopMost(titles).Should().ContainSingle().Which.Id.Should().Be(show);
    }

    [Fact]
    public void A_new_season_of_a_known_show_is_announced_as_the_season()
    {
        var show = Guid.NewGuid();
        var season = Guid.NewGuid();
        var titles = new List<AddedTitle>
        {
            new(season, ApiMediaType.Season, null, show),
            new(Guid.NewGuid(), ApiMediaType.Episode, season, show)
        };

        AddedTitleAnnouncer.TopMost(titles).Should().ContainSingle().Which.Id.Should().Be(season);
    }

    [Fact]
    public void New_episodes_of_a_known_season_are_each_announced_and_tracks_never_are()
    {
        var season = Guid.NewGuid();
        var titles = new List<AddedTitle>
        {
            new(Guid.NewGuid(), ApiMediaType.Episode, season, Guid.NewGuid()),
            new(Guid.NewGuid(), ApiMediaType.Episode, season, Guid.NewGuid()),
            new(Guid.NewGuid(), ApiMediaType.Track, null, null)
        };

        AddedTitleAnnouncer.TopMost(titles).Should().HaveCount(2).And.OnlyContain(t => t.Type == ApiMediaType.Episode);
    }

    [Fact]
    public async Task A_library_with_nothing_in_it_yet_announces_nothing_on_its_first_scan()
    {
        _queries.LibraryHasTitlesAsync(_library).Returns(false);

        (await _announcer.StartAsync(_library)).Should().BeNull();
    }

    [Fact]
    public async Task A_title_is_announced_once_even_when_two_scans_see_it()
    {
        var movie = Guid.NewGuid();
        Added(new AddedTitle(movie, ApiMediaType.Movie, null, null));

        await _announcer.AnnounceAsync(_library, DateTime.UtcNow.AddMinutes(-5));
        await _announcer.AnnounceAsync(_library, DateTime.UtcNow.AddMinutes(-5));

        _publisher.Received(1).Publish(OutgoingWebhookEvents.ItemAdded, Arg.Is<ItemAddedData>(d => d.Kind == "Movie"), movie);
    }

    [Fact]
    public async Task One_pass_announces_at_most_a_hundred_titles()
    {
        Added(Enumerable.Range(0, 150).Select(_ => new AddedTitle(Guid.NewGuid(), ApiMediaType.Movie, null, null)).ToArray());

        await _announcer.AnnounceAsync(_library, DateTime.UtcNow.AddMinutes(-5));

        _publisher.Received(AddedTitleAnnouncer.MaxPerPass).Publish(OutgoingWebhookEvents.ItemAdded, Arg.Any<object>(), Arg.Any<Guid?>());
    }

    [Fact]
    public async Task Titles_past_the_limit_are_not_marked_as_announced()
    {
        var titles = Enumerable.Range(0, 150).Select(_ => new AddedTitle(Guid.NewGuid(), ApiMediaType.Movie, null, null)).ToArray();
        Added(titles);
        await _announcer.AnnounceAsync(_library, DateTime.UtcNow.AddMinutes(-5));
        _publisher.ClearReceivedCalls();

        Added(titles[^1]);
        await _announcer.AnnounceAsync(_library, DateTime.UtcNow.AddMinutes(-5));

        _publisher.Received(1).Publish(OutgoingWebhookEvents.ItemAdded, Arg.Any<ItemAddedData>(), titles[^1].Id);
    }

    [Fact]
    public async Task A_new_album_is_announced_with_its_artist()
    {
        var album = new AlbumAddedData(Guid.NewGuid(), "Rumours", "Fleetwood Mac", 1977, _library, "Music");
        _queries.AddedSinceAsync(_library, Arg.Any<DateTime>(), null).Returns(new AddedTitles([], [album]));

        await _announcer.AnnounceAsync(_library, DateTime.UtcNow.AddMinutes(-5));

        _publisher.Received(1).Publish(OutgoingWebhookEvents.ItemAdded, album, null);
    }
}

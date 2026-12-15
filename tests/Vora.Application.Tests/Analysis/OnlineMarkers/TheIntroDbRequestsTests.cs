using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.TheIntroDb;

namespace Vora.Application.Tests.Analysis.OnlineMarkers;

public class TheIntroDbRequestsTests
{
    private static RemoteExternalIdsDto Ids(string? tmdb = null, string? tvdb = null, string? imdb = null) =>
        new() { TmdbId = tmdb, TvdbId = tvdb, ImdbId = imdb };

    [Fact]
    public void A_movie_is_looked_up_by_its_tmdb_id_with_its_length()
    {
        var address = TheIntroDbRequests.MediaAddress(new MarkerLookupQuery
        {
            ExternalIds = Ids("329865", "123", "tt2543164"),
            Duration = TimeSpan.FromMinutes(116),
            FilePath = "/media/Movies/Arrival (2016)/Arrival (2016).mkv",
        });

        address.Should().Be("media?tmdb_id=329865&duration_ms=6960000&details=true");
    }

    [Fact]
    public void An_episode_in_tvdb_order_is_looked_up_by_the_show_tvdb_id_and_pins_the_episode()
    {
        var address = TheIntroDbRequests.MediaAddress(new MarkerLookupQuery
        {
            IsEpisode = true,
            ExternalIds = Ids("1399", "121361"),
            EpisodeIds = Ids(tvdb: "3254641"),
            Season = 1,
            Episode = 2,
        });

        address.Should().Be("media?tvdb_id=121361&season=1&episode=2&tvdb_episode_id=3254641&details=true");
    }

    [Fact]
    public void An_episode_in_tmdb_order_is_looked_up_by_the_show_tmdb_id_without_the_tvdb_episode()
    {
        var address = TheIntroDbRequests.MediaAddress(new MarkerLookupQuery
        {
            IsEpisode = true,
            ExternalIds = Ids("1399", "121361"),
            EpisodeIds = Ids(tvdb: "3254641"),
            Numbering = EpisodeNumbering.Tmdb,
            Season = 1,
            Episode = 2,
        });

        address.Should().Be("media?tmdb_id=1399&season=1&episode=2&details=true");
    }

    [Fact]
    public void A_title_with_only_an_imdb_id_is_looked_up_by_it_and_one_with_no_id_is_not_looked_up()
    {
        TheIntroDbRequests.MediaAddress(new MarkerLookupQuery { ExternalIds = Ids(imdb: "tt0111161") })
            .Should().Be("media?imdb_id=tt0111161&details=true");
        TheIntroDbRequests.MediaAddress(new MarkerLookupQuery { ExternalIds = Ids("not-a-number") }).Should().BeNull();
        TheIntroDbRequests.MediaAddress(new MarkerLookupQuery { IsEpisode = true, ExternalIds = Ids("1399"), Season = 1 }).Should().BeNull();
    }

    [Fact]
    public void The_first_usable_segment_of_each_kind_is_kept_and_open_ends_stay_open()
    {
        var response = new TheIntroDbMediaResponse
        {
            Intro = [new TheIntroDbSegment { StartMs = null, EndMs = null }, new TheIntroDbSegment { StartMs = null, EndMs = 52_000 }, new TheIntroDbSegment { StartMs = 0, EndMs = 60_000 }],
            Recap = [new TheIntroDbSegment { StartMs = 10_000, EndMs = 5_000 }],
            Credits = [new TheIntroDbSegment { StartMs = 2_500_000, EndMs = null }],
            Preview = null,
        };

        var segments = TheIntroDbRequests.Segments(response, 0);

        segments.Should().BeEquivalentTo(new[]
        {
            new OnlineSegment { Type = OnlineSegmentType.Intro, Start = null, End = TimeSpan.FromSeconds(52) },
            new OnlineSegment { Type = OnlineSegmentType.Credits, Start = TimeSpan.FromSeconds(2500), End = null },
        });
    }

    [Fact]
    public void Segments_below_the_minimum_confidence_are_left_out()
    {
        var response = new TheIntroDbMediaResponse
        {
            Intro = [new TheIntroDbSegment { StartMs = 0, EndMs = 52_000, Confidence = 0.4 }],
            Credits = [new TheIntroDbSegment { StartMs = 2_500_000, EndMs = 2_600_000, Confidence = 0.9 }],
        };

        TheIntroDbRequests.Segments(response, 50).Select(s => s.Type).Should().Equal(OnlineSegmentType.Credits);
        TheIntroDbRequests.Segments(response, 0).Should().HaveCount(2);
    }

    [Fact]
    public void A_shared_intro_from_the_start_is_sent_with_no_start_and_credits_to_the_end_with_no_end()
    {
        var media = new MarkerLookupQuery
        {
            IsEpisode = true,
            ExternalIds = Ids("1399", "121361"),
            EpisodeIds = Ids(tvdb: "3254641"),
            Season = 1,
            Episode = 2,
            Duration = TimeSpan.FromMinutes(55),
        };

        var intro = TheIntroDbRequests.Submission(new MarkerShareRequest { Media = media, Segment = new OnlineSegment { Type = OnlineSegmentType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(90) } });
        var credits = TheIntroDbRequests.Submission(new MarkerShareRequest { Media = media, Segment = new OnlineSegment { Type = OnlineSegmentType.Credits, Start = TimeSpan.FromMinutes(53), End = null } });

        intro.Should().BeEquivalentTo(new TheIntroDbSubmission
        {
            Type = "tv",
            Segment = "intro",
            TvdbId = 121361,
            Season = 1,
            Episode = 2,
            TvdbEpisodeId = 3254641,
            VideoDurationMs = 3_300_000,
            StartMs = null,
            EndMs = 90_000,
        });
        credits.Should().BeEquivalentTo(new { Segment = "credits", StartMs = 3_180_000L, EndMs = (long?)null });
    }

    [Theory]
    [InlineData(EpisodeNumbering.Tvdb, "1399", null)]
    [InlineData(EpisodeNumbering.Tmdb, null, "121361")]
    public void An_episode_is_not_shared_without_the_id_its_numbers_belong_to(EpisodeNumbering numbering, string? tmdb, string? tvdb)
    {
        var media = new MarkerLookupQuery { IsEpisode = true, ExternalIds = Ids(tmdb, tvdb), Season = 1, Episode = 2, Numbering = numbering, Duration = TimeSpan.FromMinutes(55) };

        TheIntroDbRequests.Submission(new MarkerShareRequest { Media = media, Segment = new OnlineSegment { Type = OnlineSegmentType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(90) } })
            .Should().BeNull();
    }

    [Fact]
    public void A_movie_is_shared_by_its_tmdb_id_and_an_intro_with_no_end_is_not_shared()
    {
        var movie = new MarkerLookupQuery { ExternalIds = Ids("329865", "555") };

        TheIntroDbRequests.Submission(new MarkerShareRequest { Media = movie, Segment = new OnlineSegment { Type = OnlineSegmentType.Credits, Start = TimeSpan.FromMinutes(100), End = TimeSpan.FromMinutes(110) } })
            .Should().BeEquivalentTo(new { Type = "movie", TmdbId = 329865L, TvdbId = (long?)null, Season = (int?)null });
        TheIntroDbRequests.Submission(new MarkerShareRequest { Media = movie, Segment = new OnlineSegment { Type = OnlineSegmentType.Intro, Start = TimeSpan.FromSeconds(5), End = null } })
            .Should().BeNull();
    }
}

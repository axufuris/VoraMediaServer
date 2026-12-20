using Vora.Application.Requests.Approval;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;

namespace Vora.Application.Tests.Requests.Approval;

public class RequestApprovalPolicyTests
{
    private const int ActionAdventure = 10759;
    private const int Comedy = 35;
    private const int Crime = 80;
    private const int Drama = 18;
    private const int SciFiFantasy = 10765;
    private const int Soap = 10766;
    private const int Talk = 10767;

    private static SeriesFactsDto Show(string? type, string? status, int[] genres, int[] episodesPerSeason, int specials = 0) => new()
    {
        SeriesType = type,
        Status = status,
        Genres = genres.Select(id => new SeriesGenreDto { Id = id, Name = $"Genre {id}" }).ToList(),
        NumberOfSeasons = episodesPerSeason.Length,
        NumberOfEpisodes = episodesPerSeason.Sum(),
        Seasons = (specials > 0 ? [new SeriesSeasonDto { SeasonNumber = 0, EpisodeCount = specials }] : new List<SeriesSeasonDto>())
            .Concat(episodesPerSeason.Select((count, i) => new SeriesSeasonDto { SeasonNumber = i + 1, EpisodeCount = count }))
            .ToList()
    };

    private static readonly SeriesFactsDto Chernobyl = Show("Miniseries", "Ended", [Drama], [5]);
    private static readonly SeriesFactsDto BreakingBad = Show("Scripted", "Ended", [Drama, Crime], [7, 13, 13, 13, 16], specials: 9);
    private static readonly SeriesFactsDto GameOfThrones = Show("Scripted", "Ended", [SciFiFantasy, Drama, ActionAdventure], [10, 10, 10, 10, 10, 10, 7, 6], specials: 300);
    private static readonly SeriesFactsDto Friends = Show("Scripted", "Ended", [Comedy], [24, 24, 25, 23, 23, 23, 23, 23, 23, 17], specials: 39);
    private static readonly SeriesFactsDto DailySoap = Show("Scripted", "Returning Series", [Soap],
        [7, 102, 105, 74, 67, 62, 61, 3, 50, 104, 7, 9, 5, 2, 43, 7, 6, 5, 16, 2, 27, 4, 6, 2, 2, 2, 2, 76, 41, 2, 36, 7, 80, 2, 14, 36, 77, 17, 4, 208, 6, 3, 25, 13, 3, 14, 4, 261, 158, 171, 61, 264, 258, 260, 253, 210, 22, 11, 95, 134, 220, 266, 177, 160, 157, 155, 243, 1], specials: 47);
    private static readonly SeriesFactsDto ShortTalkShow = Show("Talk Show", "Ended", [Talk, Comedy], [10]);
    private static readonly SeriesFactsDto LongRunningDrama = Show("Scripted", "Returning Series", [Drama],
        [9, 27, 24, 16, 24, 22, 22, 23, 24, 24, 24, 24, 24, 24, 25, 21, 17, 20, 20, 10, 18, 18, 7], specials: 71);

    private static RequestApprovalDecision Conditional(SeriesFactsDto? facts, RequestApprovalRules? rules = null, IReadOnlyList<SeasonHoldingDto>? holdings = null) =>
        RequestApprovalPolicy.Decide(RequestApprovalMode.Conditional, rules ?? RequestApprovalRules.Recommended(), RequestedTitle.Show(facts, holdings));

    public static TheoryData<string, SeriesFactsDto> AutoApprovedShows => new()
    {
        { "Chernobyl", Chernobyl },
        { "Breaking Bad", BreakingBad },
        { "Game of Thrones", GameOfThrones }
    };

    [Theory]
    [MemberData(nameof(AutoApprovedShows))]
    public void Everyday_shows_are_approved_with_the_recommended_rules(string title, SeriesFactsDto show)
    {
        var decision = Conditional(show);

        decision.Approve.Should().BeTrue(title);
        decision.Reasons.Should().BeEmpty();
        decision.Messages.Should().BeEmpty();
    }

    [Fact]
    public void Breaking_bad_counts_its_five_seasons_and_not_its_specials()
    {
        var decision = Conditional(BreakingBad);

        decision.MissingEpisodes.Should().Be(62);
        decision.MissingSeasons.Should().Be(5);
    }

    [Fact]
    public void Friends_waits_because_it_has_more_episodes_than_the_limit()
    {
        var decision = Conditional(Friends);

        decision.Approve.Should().BeFalse();
        decision.Reasons.Should().Equal(RequestApprovalReasons.EpisodeLimitExceeded);
        decision.MissingEpisodes.Should().Be(228);
        decision.MissingSeasons.Should().Be(10);
        decision.Messages.Should().ContainSingle().Which.Should().Be("228 missing episodes is more than the limit of 100.");
    }

    [Fact]
    public void A_daily_soap_breaks_every_size_rule_and_its_genre_rule()
    {
        var decision = Conditional(DailySoap);

        decision.Approve.Should().BeFalse();
        decision.Reasons.Should().BeEquivalentTo(
            RequestApprovalReasons.GenreRequiresApproval,
            RequestApprovalReasons.EpisodeLimitExceeded,
            RequestApprovalReasons.SeasonLimitExceeded,
            RequestApprovalReasons.EpisodesPerSeasonLimitExceeded);
        decision.Messages.Should().Contain("Genre Soap needs approval.");
    }

    [Fact]
    public void A_short_talk_show_waits_for_what_it_is_not_for_its_size()
    {
        var decision = Conditional(ShortTalkShow);

        decision.Approve.Should().BeFalse();
        decision.Reasons.Should().BeEquivalentTo(RequestApprovalReasons.SeriesTypeRequiresApproval, RequestApprovalReasons.GenreRequiresApproval);
        decision.MissingEpisodes.Should().Be(10);
        decision.Messages.Should().Equal("Show type Talk Show needs approval.", "Genre Talk needs approval.");
    }

    [Fact]
    public void A_long_running_drama_waits_for_its_episodes_and_seasons()
    {
        var decision = Conditional(LongRunningDrama);

        decision.Approve.Should().BeFalse();
        decision.Reasons.Should().BeEquivalentTo(RequestApprovalReasons.EpisodeLimitExceeded, RequestApprovalReasons.SeasonLimitExceeded);
        decision.MissingEpisodes.Should().Be(467);
        decision.MissingSeasons.Should().Be(23);
    }

    [Fact]
    public void Each_limit_can_be_switched_off_on_its_own()
    {
        var rules = RequestApprovalRules.Recommended();
        rules.MaxMissingEpisodes.Enabled = false;

        Conditional(Friends, rules).Approve.Should().BeTrue();
        Conditional(LongRunningDrama, rules).Reasons.Should().Equal(RequestApprovalReasons.SeasonLimitExceeded);

        rules.MaxMissingSeasons.Enabled = false;
        Conditional(LongRunningDrama, rules).Approve.Should().BeTrue();
    }

    [Fact]
    public void A_limit_is_only_broken_by_going_over_it()
    {
        var rules = RequestApprovalRules.Recommended();
        rules.MaxMissingEpisodes.Value = 228;

        Conditional(Friends, rules).Approve.Should().BeTrue();
    }

    [Fact]
    public void Specials_count_towards_the_limits_only_when_asked()
    {
        var rules = RequestApprovalRules.Recommended();
        rules.MaxMissingEpisodes.Value = 70;

        Conditional(BreakingBad, rules).Approve.Should().BeTrue();

        rules.IncludeSpecials = true;
        var decision = Conditional(BreakingBad, rules);
        decision.MissingEpisodes.Should().Be(71);
        decision.MissingSeasons.Should().Be(6);
        decision.Reasons.Should().Equal(RequestApprovalReasons.EpisodeLimitExceeded);
    }

    [Fact]
    public void Episodes_already_downloaded_or_queued_are_left_out_unless_the_rules_count_them()
    {
        var holdings = new List<SeasonHoldingDto>
        {
            new() { SeasonNumber = 1, DownloadedEpisodes = 24 },
            new() { SeasonNumber = 2, DownloadedEpisodes = 20, QueuedEpisodes = 4 }
        };

        Conditional(Friends, holdings: holdings).MissingEpisodes.Should().Be(180);

        var countExisting = RequestApprovalRules.Recommended();
        countExisting.CountExistingEpisodes = true;
        Conditional(Friends, countExisting, holdings).MissingEpisodes.Should().Be(224);

        var countBoth = RequestApprovalRules.Recommended();
        countBoth.CountExistingEpisodes = true;
        countBoth.CountQueuedEpisodes = true;
        var decision = Conditional(Friends, countBoth, holdings);
        decision.MissingEpisodes.Should().Be(228);
        decision.MissingSeasons.Should().Be(10);
    }

    [Fact]
    public void A_season_that_is_already_complete_is_not_missing()
    {
        var holdings = new List<SeasonHoldingDto> { new() { SeasonNumber = 1, DownloadedEpisodes = 5 } };

        var decision = Conditional(Chernobyl, holdings: holdings);

        decision.MissingEpisodes.Should().Be(0);
        decision.MissingSeasons.Should().Be(0);
        decision.Approve.Should().BeTrue();
    }

    [Fact]
    public void A_show_whose_details_cannot_be_read_waits()
    {
        var decision = Conditional(null);

        decision.Reasons.Should().Equal(RequestApprovalReasons.MetadataUnavailable);
        decision.MissingEpisodes.Should().BeNull();
        decision.MissingSeasons.Should().BeNull();
    }

    [Fact]
    public void A_show_whose_details_cannot_be_read_is_sent_when_incomplete_details_are_allowed()
    {
        var rules = RequestApprovalRules.Recommended();
        rules.RequireApprovalForIncompleteMetadata = false;

        Conditional(null, rules).Approve.Should().BeTrue();
    }

    [Fact]
    public void Missing_details_are_named_and_an_unknown_type_needs_approval()
    {
        var show = Show(null, null, [], [10]);

        var decision = Conditional(show);

        decision.Reasons.Should().BeEquivalentTo(RequestApprovalReasons.MetadataIncomplete, RequestApprovalReasons.SeriesTypeRequiresApproval);
        decision.Messages.Should().Contain("TMDB has no show type, status, genres for this show.");
    }

    [Fact]
    public void A_show_with_no_episode_counts_is_incomplete()
    {
        var show = Show("Scripted", "Ended", [Drama], [10]);
        show.Seasons[0].EpisodeCount = null;

        Conditional(show).Reasons.Should().Equal(RequestApprovalReasons.MetadataIncomplete);
    }

    [Fact]
    public void A_show_whose_season_count_disagrees_with_its_seasons_is_inconsistent()
    {
        var show = Show("Scripted", "Returning Series", [Drama], [10, 10]);
        show.NumberOfSeasons = 3;

        var decision = Conditional(show);

        decision.Reasons.Should().Equal(RequestApprovalReasons.MetadataInconsistent);
        decision.Messages.Should().Equal("TMDB lists 2 seasons but says the show has 3.");
    }

    [Fact]
    public void Incomplete_details_are_let_through_when_the_rules_allow_it()
    {
        var rules = RequestApprovalRules.Recommended();
        rules.RequireApprovalForIncompleteMetadata = false;
        var show = Show("Scripted", null, [], [10]);

        Conditional(show, rules).Approve.Should().BeTrue();
    }

    [Theory]
    [InlineData("Scripted", true)]
    [InlineData("Miniseries", true)]
    [InlineData("Documentary", true)]
    [InlineData("Reality", true)]
    [InlineData("News", false)]
    [InlineData("Talk Show", false)]
    [InlineData("Video", false)]
    [InlineData("Something new", false)]
    public void Programme_types_follow_the_recommended_toggles(string type, bool approved)
    {
        var decision = Conditional(Show(type, "Ended", [Drama], [6]));

        decision.Approve.Should().Be(approved);
        if (!approved) decision.Reasons.Should().Equal(RequestApprovalReasons.SeriesTypeRequiresApproval);
    }

    [Theory]
    [InlineData(10763)]
    [InlineData(10766)]
    [InlineData(10767)]
    public void News_soap_and_talk_genres_need_approval(int genre)
    {
        Conditional(Show("Scripted", "Ended", [Drama, genre], [6])).Reasons.Should().Equal(RequestApprovalReasons.GenreRequiresApproval);
    }

    [Fact]
    public void A_status_switched_to_manual_holds_the_show()
    {
        var rules = RequestApprovalRules.Recommended();
        rules.ManualStatuses = ["Returning Series"];

        Conditional(Chernobyl, rules).Approve.Should().BeTrue();
        var decision = Conditional(Show("Scripted", "Returning Series", [Drama], [6]), rules);
        decision.Reasons.Should().Equal(RequestApprovalReasons.StatusRequiresApproval);
        decision.Messages.Should().Equal("Shows with the status Returning Series need approval.");
    }

    [Fact]
    public void Shows_can_be_held_as_a_whole()
    {
        var rules = RequestApprovalRules.Recommended();
        rules.AutoApproveShows = false;

        Conditional(Chernobyl, rules).Reasons.Should().Equal(RequestApprovalReasons.ShowsRequireApproval);
    }

    [Fact]
    public void Movies_are_approved_unless_the_rules_hold_them()
    {
        var rules = RequestApprovalRules.Recommended();
        RequestApprovalPolicy.Decide(RequestApprovalMode.Conditional, rules, RequestedTitle.Movie()).Approve.Should().BeTrue();

        rules.AutoApproveMovies = false;
        RequestApprovalPolicy.Decide(RequestApprovalMode.Conditional, rules, RequestedTitle.Movie()).Reasons
            .Should().Equal(RequestApprovalReasons.MoviesRequireApproval);
    }

    [Fact]
    public void Manual_mode_holds_everything_and_still_reports_the_size()
    {
        var decision = RequestApprovalPolicy.Decide(RequestApprovalMode.Manual, RequestApprovalRules.Recommended(), RequestedTitle.Show(Chernobyl));

        decision.Reasons.Should().Equal(RequestApprovalReasons.ManualApprovalMode);
        decision.MissingEpisodes.Should().Be(5);
    }

    [Fact]
    public void Automatic_mode_approves_everything()
    {
        RequestApprovalPolicy.Decide(RequestApprovalMode.Automatic, RequestApprovalRules.Recommended(), RequestedTitle.Show(DailySoap))
            .Approve.Should().BeTrue();
    }

    [Fact]
    public void Every_rule_reports_what_it_found_and_whether_it_passed()
    {
        var decision = Conditional(Friends);

        decision.Checks.Select(c => (c.Rule, c.Found, c.Allowed, c.Outcome)).Should().Equal(
            ("Approval mode", "Conditional", "Requests that pass every rule are sent", ApprovalCheckOutcome.Passed),
            ("TV shows", "A TV show", "Sent automatically", ApprovalCheckOutcome.Passed),
            ("TMDB details", "Complete", "Complete and consistent", ApprovalCheckOutcome.Passed),
            ("Show type", "Scripted", "Needs approval: News, Talk Show, Video, Unknown", ApprovalCheckOutcome.Passed),
            ("Genres", "Comedy", "Needs approval: News, Soap, Talk", ApprovalCheckOutcome.Passed),
            ("Status", "Ended", "None need approval", ApprovalCheckOutcome.Passed),
            ("Missing episodes", "228", "At most 100", ApprovalCheckOutcome.Failed),
            ("Missing seasons", "10", "At most 10", ApprovalCheckOutcome.Passed),
            ("Episodes in a season", "25 (season 3)", "At most 40", ApprovalCheckOutcome.Passed));
    }

    [Fact]
    public void A_switched_off_limit_is_reported_as_off_with_the_count_it_would_have_checked()
    {
        var rules = RequestApprovalRules.Recommended();
        rules.MaxMissingEpisodes.Enabled = false;

        var check = Conditional(Friends, rules).Checks.Single(c => c.Rule == "Missing episodes");

        check.Should().Be(new RequestApprovalCheck("Missing episodes", "228", "No limit", ApprovalCheckOutcome.Off));
    }

    [Fact]
    public void A_show_tmdb_cannot_read_reports_the_failed_details_check_and_stops()
    {
        var decision = Conditional(null);

        decision.Checks.Last().Should().Be(new RequestApprovalCheck("TMDB details", "Couldn't be read", "Required", ApprovalCheckOutcome.Failed));
        decision.Checks.Should().NotContain(c => c.Rule == "Missing episodes");
    }

    [Fact]
    public void Manual_mode_reports_the_mode_as_the_failed_rule()
    {
        var decision = RequestApprovalPolicy.Decide(RequestApprovalMode.Manual, RequestApprovalRules.Recommended(), RequestedTitle.Show(Friends));

        decision.Checks.Should().ContainSingle().Which.Should().Be(
            new RequestApprovalCheck("Approval mode", "Manual", "Only Conditional or Automatic send requests", ApprovalCheckOutcome.Failed));
    }
}

using Vora.Application.Iptv;
using Vora.Application.Iptv.Dtos;
using Vora.Domain.Entities.Iptv;

namespace Vora.Application.Tests.Iptv;

public class LiveTvSearchMatcherTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 15, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_programme_is_found_by_a_word_in_its_description()
    {
        var sport = Channel("sport.uk", "Sports 1", "401");
        var guide = Guide(Program("sport.uk", "Live Premier League", Now.AddHours(2), "Arsenal v Chelsea, kick-off 17:30."));

        var hits = Find("arsenal", [sport], guide);

        hits.Should().ContainSingle();
        hits[0].Match.Should().Be(LiveTvSearchMatch.Program);
        hits[0].Program?.Title.Should().Be("Live Premier League");
        hits[0].IsLive.Should().BeFalse();
    }

    [Fact]
    public void An_event_channel_is_found_by_its_name_with_what_is_on_now()
    {
        var onNow = Program("event.03", "Football", Now.AddMinutes(-30));
        var events = Channel("event.03", "Live Football 03 : Arsenal vs Chelsea 17:30", "903");

        var hits = Find("Arsenal Chelsea", [events], Guide(onNow));

        hits.Should().ContainSingle();
        hits[0].Match.Should().Be(LiveTvSearchMatch.Channel);
        hits[0].IsLive.Should().BeTrue();
        hits[0].Program.Should().BeSameAs(onNow);
    }

    [Fact]
    public void A_channel_is_found_by_its_number()
    {
        var bbc = Channel("bbc1", "BBC One", "101");
        var other = Channel("other", "Channel 1010", "1010");

        Find("101", [bbc, other], Guide()).Select(h => h.Channel).Should().Equal(bbc);
    }

    [Fact]
    public void Every_word_has_to_be_there_in_any_order_and_case_and_without_accents()
    {
        var channel = Channel("c1", "Cinema", "5");
        var guide = Guide(
            Program("c1", "Amélie", Now.AddHours(1), "A shy waitress in Montmartre"),
            Program("c1", "Amelia", Now.AddHours(3), "A pilot"));

        Find("MONTMARTRE amelie", [channel], guide).Select(h => h.Program?.Title).Should().Equal("Amélie");
        Find("amelie pilot", [channel], guide).Should().BeEmpty();
    }

    [Fact]
    public void Programmes_that_have_ended_are_left_out()
    {
        var channel = Channel("c1", "News", "1");
        var guide = Guide(
            Program("c1", "Evening News", Now.AddHours(-3)),
            Program("c1", "Evening News", Now.AddHours(21)));

        Find("evening news", [channel], guide).Should().ContainSingle().Which.Program?.StartTime.Should().Be(Now.AddHours(21));
    }

    [Fact]
    public void Programmes_the_profile_may_not_see_are_never_matched()
    {
        var channel = Channel("c1", "Movies", "7");
        var guide = Guide(Program("c1", "Late Horror", Now.AddHours(4), rating: "TV-MA"));

        var hits = LiveTvSearchMatcher.Find("horror", [channel], guide, p => p.ContentRating != "TV-MA", Now, 10);

        hits.Should().BeEmpty();
    }

    [Fact]
    public void What_is_on_now_comes_first_then_by_start_time()
    {
        var a = Channel("a", "Alpha", "1");
        var b = Channel("b", "Bravo", "2");
        var guide = Guide(
            Program("a", "Darts Final", Now.AddHours(5)),
            Program("b", "Darts Final", Now.AddHours(1)),
            Program("a", "Darts Live", Now.AddMinutes(-10)));

        var hits = Find("darts", [a, b], guide);

        hits.Select(h => (h.Channel.Name, h.IsLive, h.Program?.StartTime)).Should().Equal(
            ("Alpha", true, Now.AddMinutes(-10)),
            ("Bravo", false, Now.AddHours(1)),
            ("Alpha", false, Now.AddHours(5)));
    }

    [Fact]
    public void A_title_match_comes_before_a_description_match_at_the_same_time()
    {
        var a = Channel("a", "Alpha", "1");
        var b = Channel("b", "Bravo", "2");
        var start = Now.AddHours(2);
        var guide = Guide(
            Program("a", "Match of the Day", start, "Highlights including Arsenal"),
            Program("b", "Arsenal Weekly", start));

        Find("arsenal", [a, b], guide).Select(h => h.Program?.Title).Should().Equal("Arsenal Weekly", "Match of the Day");
    }

    [Fact]
    public void Every_title_match_comes_before_any_description_match_even_one_on_now()
    {
        var a = Channel("a", "Alpha", "1");
        var b = Channel("b", "Bravo", "2");
        var c = Channel("c", "Charlie", "3");
        var guide = Guide(
            Program("a", "Live Premier League", Now.AddMinutes(-10), "Arsenal v Chelsea"),
            Program("b", "Arsenal Legends", Now.AddHours(30)),
            Program("c", "Arsenal Weekly", Now.AddMinutes(-20)));

        Find("arsenal", [a, b, c], guide).Select(h => h.Program?.Title).Should().Equal("Arsenal Weekly", "Arsenal Legends", "Live Premier League");
    }

    [Fact]
    public void A_channel_found_by_name_is_listed_once_not_for_each_of_its_programmes()
    {
        var channel = Channel("c1", "Arsenal TV", "88");
        var guide = Guide(
            Program("c1", "Arsenal Classics", Now.AddMinutes(-5)),
            Program("c1", "Arsenal Classics", Now.AddHours(1)));

        Find("arsenal", [channel], guide).Should().ContainSingle().Which.Match.Should().Be(LiveTvSearchMatch.Channel);
    }

    [Fact]
    public void Results_stop_at_the_limit()
    {
        var channel = Channel("c1", "Quiz", "3");
        var guide = Guide(Enumerable.Range(1, 30).Select(i => Program("c1", "Quiz Time", Now.AddHours(i))).ToArray());

        LiveTvSearchMatcher.Find("quiz time", [channel], guide, _ => true, Now, 5).Should().HaveCount(5);
    }

    [Theory]
    [InlineData("Amélie", "amelie")]
    [InlineData("  It’s   Always  Sunny ", "its always sunny")]
    [InlineData("Ça va", "ca va")]
    public void Fold_drops_case_accents_apostrophes_and_extra_spaces(string text, string folded) =>
        LiveTvSearchMatcher.Fold(text).Should().Be(folded);

    private static IReadOnlyList<LiveTvSearchHit> Find(string query, IReadOnlyList<IptvChannel> channels, Dictionary<string, List<IptvProgramDto>> guide) =>
        LiveTvSearchMatcher.Find(query, channels, guide, _ => true, Now, 40);

    private static IptvChannel Channel(string id, string name, string number) => new()
    {
        ExternalChannelId = id,
        Name = name,
        ChannelNumber = number,
        StreamUrl = "http://example.com/" + id
    };

    private static IptvProgramDto Program(string channelId, string title, DateTime start, string? description = null, string rating = "NR") => new()
    {
        Id = $"{channelId}-{start.Ticks}",
        ChannelId = channelId,
        Title = title,
        Description = description,
        StartTime = start,
        EndTime = start.AddHours(1),
        ContentRating = rating
    };

    private static Dictionary<string, List<IptvProgramDto>> Guide(params IptvProgramDto[] programs) =>
        programs.GroupBy(p => p.ChannelId).ToDictionary(g => g.Key, g => g.OrderBy(p => p.StartTime).ToList(), StringComparer.OrdinalIgnoreCase);
}

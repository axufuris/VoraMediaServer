using Vora.Application.Posters;
using Vora.Domain.Entities.Media;

namespace Vora.Application.Tests.Posters;

// The Multi-Audio tag is about languages, not about how many audio tracks a file
// carries (issue #307).
public class OverlayAudioLanguagesTests
{
    private static MediaAudioTrack Track(string? language, string? title = null, int channels = 6) =>
        new() { Language = language, Title = title, Channels = channels, Codec = "eac3" };

    [Fact]
    public void Two_languages_make_a_title_multi_audio()
    {
        OverlayAudioLanguages.HasMultiple([Track("eng"), Track("jpn")]).Should().BeTrue();
    }

    [Fact]
    public void One_language_in_two_mixes_is_not_multi_audio()
    {
        OverlayAudioLanguages.HasMultiple([Track("eng", channels: 6), Track("eng", channels: 2)]).Should().BeFalse();
    }

    [Fact]
    public void An_English_commentary_beside_the_English_track_is_not_multi_audio()
    {
        OverlayAudioLanguages.HasMultiple([Track("eng"), Track("eng", "Director's commentary", 2)]).Should().BeFalse();
    }

    [Theory]
    [InlineData("eng", "en")]
    [InlineData("eng", "ENG")]
    [InlineData("eng", "en-US")]
    [InlineData("eng", "English")]
    [InlineData("fra", "fre")]
    [InlineData("deu", "ger")]
    public void The_same_language_written_two_ways_counts_once(string first, string second)
    {
        OverlayAudioLanguages.HasMultiple([Track(first), Track(second)]).Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("und")]
    [InlineData("UND")]
    [InlineData("zxx")]
    [InlineData("mul")]
    [InlineData("mis")]
    public void A_track_with_no_known_language_counts_for_none(string? unknown)
    {
        OverlayAudioLanguages.HasMultiple([Track("eng"), Track(unknown)]).Should().BeFalse();
        OverlayAudioLanguages.HasMultiple([Track(unknown), Track(unknown)]).Should().BeFalse();
    }

    [Fact]
    public void A_known_language_after_an_unknown_one_still_makes_it_multi_audio()
    {
        OverlayAudioLanguages.HasMultiple([Track(null), Track("eng"), Track("spa")]).Should().BeTrue();
    }

    [Fact]
    public void No_tracks_and_a_single_track_are_not_multi_audio()
    {
        OverlayAudioLanguages.HasMultiple([]).Should().BeFalse();
        OverlayAudioLanguages.HasMultiple([Track("jpn")]).Should().BeFalse();
    }

    [Fact]
    public void A_commentary_in_another_language_is_not_multi_audio()
    {
        OverlayAudioLanguages.HasMultiple([Track("eng"), Track("fre", "Commentary with the director", 2)]).Should().BeFalse();
    }

    [Fact]
    public void Spoken_languages_are_normalised_and_leave_out_the_unknown_ones_and_commentaries()
    {
        OverlayAudioLanguages.Spoken(
                [("eng", null), ("en", null), ("en-US", null), ("English", null), ("und", null), ("zxx", null), (null, null), ("fre", null), ("fra", null), ("deu", "German Commentary")])
            .Should().BeEquivalentTo(["eng", "fra"]);
    }

    [Fact]
    public void A_season_draws_the_tag_when_every_checked_episode_has_two_languages()
    {
        Season([["eng", "jpn"], ["en", "ja"], ["English", "Japanese", "und"]]).Should().BeTrue();
    }

    [Fact]
    public void One_episode_in_a_single_language_keeps_the_tag_off_its_season()
    {
        Season([["eng", "jpn"], ["eng"], ["eng", "jpn"]]).Should().BeFalse();
    }

    [Fact]
    public void Episodes_with_no_known_audio_language_are_left_out_of_the_season()
    {
        Season([["eng", "jpn"], [], ["und"], [null]]).Should().BeTrue();
    }

    [Fact]
    public void A_season_with_no_checked_episode_does_not_draw_the_tag()
    {
        Season([]).Should().BeFalse();
        Season([[], ["und", "mis"]]).Should().BeFalse();
    }

    [Fact]
    public void Languages_are_compared_within_one_episode_not_across_the_season()
    {
        Season([["eng"], ["fre"]]).Should().BeFalse();
    }

    [Fact]
    public void A_commentary_does_not_count_as_an_episode_language()
    {
        var season = Guid.NewGuid();
        var series = OverlayAudioLanguages.Series([
            new SeriesAudioTrack(season, 1, Guid.NewGuid(), "eng", null),
            new SeriesAudioTrack(season, 1, Guid.NewGuid(), "eng", null),
            new SeriesAudioTrack(season, 1, Guid.NewGuid(), "fre", "Commentary"),
        ]);

        series.Seasons.Should().BeEmpty();
        series.Show.Should().BeFalse();
    }

    [Fact]
    public void A_show_draws_the_tag_when_one_of_its_seasons_does()
    {
        var dual = Guid.NewGuid();
        var english = Guid.NewGuid();
        var episode = Guid.NewGuid();
        var series = OverlayAudioLanguages.Series([
            new SeriesAudioTrack(dual, 1, episode, "eng", null),
            new SeriesAudioTrack(dual, 1, episode, "jpn", null),
            new SeriesAudioTrack(english, 2, Guid.NewGuid(), "eng", null),
        ]);

        series.Seasons.Should().BeEquivalentTo([dual]);
        series.Show.Should().BeTrue();
    }

    [Fact]
    public void Specials_draw_the_tag_on_their_own_season_but_not_on_the_show()
    {
        var specials = Guid.NewGuid();
        var episode = Guid.NewGuid();
        var series = OverlayAudioLanguages.Series([
            new SeriesAudioTrack(specials, 0, episode, "eng", null),
            new SeriesAudioTrack(specials, 0, episode, "jpn", null),
            new SeriesAudioTrack(Guid.NewGuid(), 1, Guid.NewGuid(), "eng", null),
        ]);

        series.Seasons.Should().BeEquivalentTo([specials]);
        series.Show.Should().BeFalse();
    }

    [Fact]
    public void Posters_that_differ_are_the_seasons_that_changed_and_the_show_when_it_did()
    {
        var showId = Guid.NewGuid();
        var kept = Guid.NewGuid();
        var lost = Guid.NewGuid();
        var gained = Guid.NewGuid();

        new SeriesMultiAudio(new HashSet<Guid> { kept, lost }, true)
            .PostersThatDiffer(new SeriesMultiAudio(new HashSet<Guid> { kept, gained }, true), showId)
            .Should().BeEquivalentTo([lost, gained]);
        new SeriesMultiAudio(new HashSet<Guid> { kept }, true)
            .PostersThatDiffer(new SeriesMultiAudio(new HashSet<Guid>(), false), showId)
            .Should().BeEquivalentTo([kept, showId]);
    }

    private static bool Season(IEnumerable<IEnumerable<string?>> episodes) =>
        OverlayAudioLanguages.SeasonHasMultiple(episodes.Select(languages => OverlayAudioLanguages.Spoken(languages.Select(language => (language, (string?)null)))));
}

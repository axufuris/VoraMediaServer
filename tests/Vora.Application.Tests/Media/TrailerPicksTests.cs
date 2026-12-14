using Vora.Application.Media;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Media;

public class TrailerPicksTests
{
    private static readonly MediaExtraVM SeasonFile = new() { Id = Guid.NewGuid(), Title = "Season 2 trailer", ExtraType = MediaExtraType.Trailer };
    private static readonly MediaExtraVM ShowFile = new() { Id = Guid.NewGuid(), Title = "Official trailer", ExtraType = MediaExtraType.Trailer, FromShow = true };
    private static readonly MediaVideoVM SeasonLink = new() { VideoKey = "season", Type = "Trailer" };
    private static readonly MediaVideoVM ShowLink = new() { VideoKey = "show", Type = "Trailer", FromShow = true };

    private static readonly MediaExtraVM Featurette = new() { Id = Guid.NewGuid(), Title = "Making of", ExtraType = MediaExtraType.Featurette };
    private static readonly MediaVideoVM Clip = new() { VideoKey = "clip", Type = "Clip" };

    private static IEnumerable<string> Options(TrailerPickVM pick) =>
        pick.Button.Select(option => option.ExtraId is Guid id ? id == SeasonFile.Id ? "season file" : id == ShowFile.Id ? "show file" : "other file" : option.VideoKey + " link");

    [Fact]
    public void A_movie_plays_its_own_trailer_file_then_its_own_link()
    {
        var file = new MediaExtraVM { Id = Guid.NewGuid(), ExtraType = MediaExtraType.Trailer };
        var link = new MediaVideoVM { VideoKey = "movie", Type = "Trailer" };

        var pick = TrailerPicks.For("Movie", null, false, [Featurette, file], [Clip, link]);

        pick.BackdropExtraId.Should().Be(file.Id);
        pick.Button.Select(option => (option.ExtraId, option.VideoKey)).Should().Equal((file.Id, null), (null, "movie"));
    }

    [Fact]
    public void A_title_with_only_a_featurette_and_a_clip_has_no_backdrop_trailer_but_its_button_plays_the_clip()
    {
        var pick = TrailerPicks.For("Movie", null, false, [Featurette], [Clip]);

        pick.BackdropExtraId.Should().BeNull();
        pick.Button.Select(option => option.VideoKey).Should().Equal("clip");
    }

    [Fact]
    public void A_reached_season_plays_its_own_trailer_first_then_the_show_s()
    {
        var pick = TrailerPicks.For("Season", 2, true, [SeasonFile, ShowFile], [SeasonLink, ShowLink]);

        pick.BackdropExtraId.Should().Be(SeasonFile.Id);
        Options(pick).Should().Equal("season file", "show file", "season link", "show link");
    }

    [Fact]
    public void A_season_not_yet_reached_plays_the_show_s_trailer_and_keeps_its_own_for_last()
    {
        var pick = TrailerPicks.For("Season", 2, false, [SeasonFile, ShowFile], [SeasonLink, ShowLink]);

        pick.BackdropExtraId.Should().Be(ShowFile.Id);
        Options(pick).Should().Equal("show file", "show link", "season file", "season link");
    }

    [Fact]
    public void A_reached_season_without_a_file_of_its_own_backs_the_page_with_the_show_s()
    {
        var pick = TrailerPicks.For("Season", 3, true, [ShowFile], [SeasonLink]);

        pick.BackdropExtraId.Should().Be(ShowFile.Id);
        Options(pick).Should().Equal("show file", "season link");
    }

    [Fact]
    public void A_later_season_not_yet_reached_never_plays_its_own_file_behind_the_page()
    {
        var pick = TrailerPicks.For("Season", 2, false, [SeasonFile], []);

        pick.BackdropExtraId.Should().BeNull();
        Options(pick).Should().Equal("season file");
    }

    [Fact]
    public void Season_one_cannot_spoil_anything_so_it_plays_its_own_file_when_the_show_has_none()
    {
        var pick = TrailerPicks.For("Season", 1, false, [SeasonFile], [ShowLink]);

        pick.BackdropExtraId.Should().Be(SeasonFile.Id);
        Options(pick).Should().Equal("show link", "season file");
    }

    [Fact]
    public void A_scope_s_link_is_its_first_trailer_else_its_first_video()
    {
        var showClip = new MediaVideoVM { VideoKey = "show-clip", Type = "Clip", FromShow = true };

        var pick = TrailerPicks.For("Season", 2, true, [], [Clip, SeasonLink, showClip]);

        pick.BackdropExtraId.Should().BeNull();
        Options(pick).Should().Equal("season link", "show-clip link");
    }

    [Fact]
    public void A_show_reads_only_its_own_trailers()
    {
        var showOwnFile = new MediaExtraVM { Id = ShowFile.Id, ExtraType = MediaExtraType.Trailer };
        var showOwnLink = new MediaVideoVM { VideoKey = "show", Type = "Trailer" };

        var pick = TrailerPicks.For("TvShow", null, false, [showOwnFile], [showOwnLink]);

        pick.BackdropExtraId.Should().Be(ShowFile.Id);
        Options(pick).Should().Equal("show file", "show link");
    }
}

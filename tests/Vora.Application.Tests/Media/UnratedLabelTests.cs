using Vora.Application.Media;
using Vora.Domain.Entities.Media;

namespace Vora.Application.Tests.Media;

public class UnratedLabelTests
{
    private static readonly MediaAccessFilter BlocksUnrated = new() { BlockUnratedContent = true };
    private static readonly MediaAccessFilter FamilyOnly = new() { AllowedMovieRatings = ["G"], AllowedTvRatings = ["TV-G"] };

    private static bool Sees(MediaAccessFilter access, MediaItem item) =>
        MediaAccessRules.Visible(access).Compile()(item);

    [Theory]
    [InlineData("NR")]
    [InlineData("Not Rated")]
    [InlineData("UNRATED")]
    [InlineData("ur")]
    [InlineData(" nr ")]
    [InlineData("")]
    public void A_film_labelled_not_rated_counts_as_unrated(string label)
    {
        var film = new Movie { Title = "Night of the Living Dead", ContentRating = label };

        Sees(BlocksUnrated, film).Should().BeFalse();
        Sees(FamilyOnly, film).Should().BeFalse();
        Sees(new MediaAccessFilter { AllowedTvRatings = ["TV-G"] }, film).Should().BeTrue();
    }

    [Fact]
    public void A_rated_film_still_passes_blocking_unrated()
    {
        Sees(BlocksUnrated, new Movie { Title = "Gulliver's Travels", ContentRating = "G" }).Should().BeTrue();
        Sees(BlocksUnrated, new Movie { Title = "Untagged" }).Should().BeFalse();
        Sees(FamilyOnly, new Movie { Title = "Untagged" }).Should().BeTrue();
    }

    [Fact]
    public void An_episode_of_a_not_rated_show_is_unrated_too()
    {
        var show = new TvShow { Title = "Pioneer One", ContentRating = "NR" };
        var season = new Season { Title = "Season 1", TvShow = show };
        var episode = new Episode { Title = "Earthfall", Season = season };

        Sees(BlocksUnrated, show).Should().BeFalse();
        Sees(BlocksUnrated, season).Should().BeFalse();
        Sees(BlocksUnrated, episode).Should().BeFalse();

        show.ContentRating = "TV-G";
        Sees(BlocksUnrated, episode).Should().BeTrue();
        Sees(FamilyOnly, episode).Should().BeTrue();
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("NR", true)]
    [InlineData("Not Rated", true)]
    [InlineData("TV-G", false)]
    public void The_shared_label_check_reads_the_same_way(string? rating, bool unrated) =>
        ContentRatingLabels.IsUnrated(rating).Should().Be(unrated);
}

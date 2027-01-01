using SixLabors.ImageSharp;
using Vora.Application.Artwork;
using Vora.Application.Artwork.Drawn;

namespace Vora.Application.Tests.Artwork;

public sealed class DrawnCoverTests
{
    private static readonly Guid Id = Guid.Parse("7f1c1a52-6d0f-4d0b-9c58-0c6a6f0b4c11");

    [Fact]
    public void An_address_names_the_title_by_id_and_changes_with_its_name()
    {
        var address = DrawnCoverAddress.For(Id, "Salt Road");

        DrawnCoverAddress.TryParse(address, out var found).Should().BeTrue();
        found.Should().Be(Id);
        address.Should().NotContain("Salt").And.NotBe(DrawnCoverAddress.For(Id, "Salt Road Home"));
        VoraPosterAddress.Is(address).Should().BeTrue("the released apps already resize addresses that start this way");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("/api/artwork/vora/drawn/")]
    [InlineData("/api/artwork/vora/drawn/../posters.json")]
    [InlineData("/api/artwork/vora/drawn/7f1c1a52-6d0f-4d0b-9c58-0c6a6f0b4c11.png")]
    [InlineData("/api/artwork/vora/holidays/halloween.jpg")]
    public void Anything_else_is_not_a_drawn_cover(string? address) =>
        DrawnCoverAddress.TryParse(address, out _).Should().BeFalse();

    [Theory]
    [InlineData("Captain Comet", "Captain Comet #12", "Captain Comet", "#12")]
    [InlineData("Captain Comet", "Captain Comet: The Long Way", "Captain Comet", "The Long Way")]
    [InlineData("Captain Comet", "Captain Comet", "Captain Comet", null)]
    [InlineData("Captain Comet", "One Night in Orbit", "One Night in Orbit", null)]
    public void A_comic_shows_its_series_with_the_number_under_it(string series, string issue, string title, string? detail)
    {
        var cover = DrawnCover.OfIssue(series, issue);

        cover.Title.Should().Be(title);
        cover.Detail.Should().Be(detail);
    }

    [Theory]
    [InlineData(DrawnCoverKind.EBook, 1200)]
    [InlineData(DrawnCoverKind.Comic, 1200)]
    [InlineData(DrawnCoverKind.Audiobook, 800)]
    public void A_cover_has_the_shape_of_its_kind(DrawnCoverKind kind, int height)
    {
        var picture = Image.Identify(DrawnCoverArtist.Draw(new DrawnCover(kind, "Salt Road", null, "Mara Ellison")));

        picture.Width.Should().Be(800);
        picture.Height.Should().Be(height);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\uE000\uE001")]
    [InlineData("\uD83D")]
    [InlineData("👩‍👩‍👧 \u200F")]
    [InlineData("Łódź · Ūdens ceļš · Война · Θάλασσα")]
    [InlineData("Donaudampfschifffahrtselektrizitätenhauptbetriebswerkbauunterbeamtengesellschaft")]
    public void Any_title_can_be_drawn(string title)
    {
        foreach (var kind in Enum.GetValues<DrawnCoverKind>()) DrawnCoverArtist.Draw(new DrawnCover(kind, title, title, title)).Should().NotBeEmpty();
        DrawnCoverArtist.Draw(new DrawnCover(DrawnCoverKind.EBook, string.Concat(Enumerable.Repeat(title + " ", 400)), null, title)).Should().NotBeEmpty();
        DrawnCoverArtist.Draw(new DrawnCover(DrawnCoverKind.EBook, new string('W', 900), null, null)).Should().NotBeEmpty();
    }

    [Fact]
    public void The_same_title_is_always_drawn_the_same()
    {
        var cover = new DrawnCover(DrawnCoverKind.Comic, "Captain Comet", "#3", null);

        DrawnCoverArtist.Draw(cover).Should().Equal(DrawnCoverArtist.Draw(cover));
        cover.CacheKey.Should().NotBe((cover with { Detail = "#4" }).CacheKey);
    }
}

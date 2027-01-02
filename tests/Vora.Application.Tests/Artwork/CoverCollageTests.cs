using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Artwork;
using Vora.Application.Artwork.Collages;

namespace Vora.Application.Tests.Artwork;

public sealed class CoverCollageTests
{
    private static CollageCover Cover(string url) => new(Guid.NewGuid(), url);

    private static byte[] Picture(Rgba32 color, int width = 400, int height = 600)
    {
        using var image = new Image<Rgba32>(width, height, color);
        using var bytes = new MemoryStream();
        image.SaveAsPng(bytes);
        return bytes.ToArray();
    }

    [Fact]
    public void One_cover_is_shown_as_it_is_and_none_gives_nothing()
    {
        CoverCollageAddress.For([]).Should().BeNull();
        CoverCollageAddress.For([Cover("/a.jpg")]).Should().Be("/a.jpg");
        CoverCollageAddress.For([Cover("/a.jpg"), Cover("/a.jpg")]).Should().Be("/a.jpg");
    }

    [Fact]
    public void An_address_holds_the_first_four_titles_in_order_and_changes_with_their_covers()
    {
        var covers = Enumerable.Range(0, 6).Select(number => Cover($"/{number}.jpg")).ToList();

        var address = CoverCollageAddress.For(covers);

        CoverCollageAddress.TryParse(address, out var ids).Should().BeTrue();
        ids.Should().Equal(covers.Take(4).Select(cover => cover.MediaItemId));
        address.Should().NotBe(CoverCollageAddress.For([covers[0] with { Url = "/new.jpg" }, .. covers.Skip(1)]));
        VoraPosterAddress.Is(address).Should().BeTrue("the released apps already resize addresses that start this way");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("/api/artwork/vora/collage/")]
    [InlineData("/api/artwork/vora/collage/.jpg")]
    [InlineData("/api/artwork/vora/collage/../posters.json")]
    [InlineData("/api/artwork/vora/collage/7f1c1a526d0f4d0b9c580c6a6f0b4c11.jpg")]
    [InlineData("/api/artwork/vora/collage/7f1c1a526d0f4d0b9c580c6a6f0b4c11-7f1c1a526d0f4d0b9c580c6a6f0b4c11.jpg")]
    [InlineData("/api/artwork/vora/collage/7f1c1a526d0f4d0b9c580c6a6f0b4c11-nonsense.jpg")]
    [InlineData("/api/artwork/vora/holidays/halloween.jpg")]
    public void Anything_else_is_not_a_collage(string? address) =>
        CoverCollageAddress.TryParse(address, out _).Should().BeFalse();

    [Fact]
    public void Five_titles_are_refused() =>
        CoverCollageAddress.TryParse($"{CoverCollageAddress.Prefix}{string.Join('-', Enumerable.Range(0, 5).Select(_ => Guid.NewGuid().ToString("N")))}.jpg", out _).Should().BeFalse();

    [Theory]
    [InlineData(1, false, 1200)]
    [InlineData(2, false, 1200)]
    [InlineData(3, true, 800)]
    [InlineData(4, true, 800)]
    public void A_collage_has_the_shape_of_its_covers_whatever_size_they_are(int count, bool isSquare, int height)
    {
        var covers = Enumerable.Range(0, count).Select(number => Picture(new Rgba32(200, 40, 40), 50 + number * 300, 90)).ToList();

        var picture = Image.Identify(CoverCollageArtist.Draw(isSquare, covers));

        picture.Width.Should().Be(800);
        picture.Height.Should().Be(height);
    }

    [Fact]
    public void Four_covers_fill_the_corners_in_reading_order()
    {
        Rgba32[] colors = [new(220, 20, 20), new(20, 200, 20), new(20, 20, 220), new(220, 220, 20)];

        using var image = Image.Load<Rgba32>(CoverCollageArtist.Draw(false, [.. colors.Select(color => Picture(color))]));

        Point[] middles = [new(200, 300), new(600, 300), new(200, 900), new(600, 900)];
        foreach (var (middle, color) in middles.Zip(colors))
        {
            var found = image[middle.X, middle.Y];
            (Math.Abs(found.R - color.R) + Math.Abs(found.G - color.G) + Math.Abs(found.B - color.B)).Should().BeLessThan(20);
        }
    }

    [Fact]
    public void The_first_of_two_covers_lies_on_top()
    {
        using var image = Image.Load<Rgba32>(CoverCollageArtist.Draw(false, [Picture(new Rgba32(220, 20, 20)), Picture(new Rgba32(20, 20, 220))]));

        image[400, 600].R.Should().BeGreaterThan(180);
        image[700, 150].B.Should().BeGreaterThan(180);
    }
}

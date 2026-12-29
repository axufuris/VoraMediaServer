using Vora.Application.Artwork;

namespace Vora.Application.Tests.Artwork;

public class ProviderImageAddressTests
{
    [Theory]
    [InlineData("https://image.tmdb.org/t/p/w500/a.jpg", "https://image.tmdb.org/t/p/original/a.jpg")]
    [InlineData("https://image.tmdb.org/t/p/original/a.jpg", "https://image.tmdb.org/t/p/original/a.jpg")]
    [InlineData("https://artworks.thetvdb.com/banners/a.jpg", "https://artworks.thetvdb.com/banners/a.jpg")]
    [InlineData("https://image.tmdb.org/t/p/", "https://image.tmdb.org/t/p/")]
    public void A_tmdb_address_at_full_size_names_the_original(string url, string fullSize)
    {
        ProviderImageAddress.AtFullSize(url).Should().Be(fullSize);
    }

    [Theory]
    [InlineData("https://image.tmdb.org/t/p/w500/a.jpg", "https://image.tmdb.org/t/p/original/a.jpg", true)]
    [InlineData("https://image.tmdb.org/t/p/w500/a.jpg", "https://image.tmdb.org/t/p/w1280/a.jpg", true)]
    [InlineData("https://image.tmdb.org/t/p/w500/a.jpg", "https://image.tmdb.org/t/p/original/b.jpg", false)]
    [InlineData("https://artworks.thetvdb.com/a.jpg", "https://artworks.thetvdb.com/b.jpg", false)]
    [InlineData(null, "https://image.tmdb.org/t/p/w500/a.jpg", false)]
    public void The_same_image_at_another_size_is_the_same_image(string? first, string second, bool same)
    {
        ProviderImageAddress.SameImage(first, second).Should().Be(same);
    }

    [Theory]
    [InlineData("https://image.tmdb.org/t/p/original/a.jpg", "https://image.tmdb.org/t/p/w500/a.jpg", true)]
    [InlineData("https://image.tmdb.org/t/p/w1280/a.jpg", "https://image.tmdb.org/t/p/w500/a.jpg", true)]
    [InlineData("https://image.tmdb.org/t/p/w500/a.jpg", "https://image.tmdb.org/t/p/original/a.jpg", false)]
    [InlineData("https://image.tmdb.org/t/p/w500/a.jpg", "https://image.tmdb.org/t/p/w500/a.jpg", false)]
    [InlineData("https://image.tmdb.org/t/p/original/a.jpg", "https://image.tmdb.org/t/p/h632/a.jpg", true)]
    [InlineData("https://image.tmdb.org/t/p/h632/a.jpg", "https://image.tmdb.org/t/p/w500/a.jpg", false)]
    [InlineData("https://image.tmdb.org/t/p/w780/a.jpg", "https://image.tmdb.org/t/p/h632/a.jpg", false)]
    [InlineData("https://image.tmdb.org/t/p/h632/a.jpg", "https://image.tmdb.org/t/p/original/a.jpg", false)]
    public void Only_a_bigger_size_is_larger(string candidate, string current, bool larger)
    {
        ProviderImageAddress.Larger(candidate, current).Should().Be(larger);
    }
}

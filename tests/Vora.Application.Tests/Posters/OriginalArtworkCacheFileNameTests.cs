using Vora.Application.Posters;

namespace Vora.Application.Tests.Posters;

public class OriginalArtworkCacheFileNameTests
{
    [Fact]
    public void A_tmdb_poster_is_cached_under_its_original_size_path()
    {
        PosterOverlayManager.OriginalArtworkCacheFileName("https://image.tmdb.org/t/p/w500/abc123.jpg")
            .Should().Be("tporiginalabc123.jpg");
    }

    [Theory]
    [InlineData("https://image.tmdb.org/t/p/original/AbC123xyz.jpg", "tporiginalAbC123xyz.jpg")]
    [InlineData("https://image.tmdb.org/t/p/w780/8ZTVqvKDQ8emSGUEMjsS4yHAwrp.jpg", "tporiginal8ZTVqvKDQ8emSGUEMjsS4yHAwrp.jpg")]
    [InlineData("https://image.tmdb.org/t/p/original/a-b.c.png", "tporiginala-b.c.png")]
    [InlineData("https://assets.fanart.tv/fanart/movies/603/movieposter/the-matrix-52b3b8b4e4d8f.jpg", "fanartmovies603movieposterthe-matrix-52b3b8b4e4d8f.jpg")]
    public void A_normal_name_is_the_same_as_it_has_always_been(string url, string expected)
    {
        PosterOverlayManager.OriginalArtworkCacheFileName(url).Should().Be(expected);
    }

    [Fact]
    public void An_odd_name_is_made_safe()
    {
        PosterOverlayManager.OriginalArtworkCacheFileName("https://example.com/a..b.jpg").Should().Be("a․.b.jpg");
        PosterOverlayManager.OriginalArtworkCacheFileName("https://example.com/con").Should().Be("con_");
        PosterOverlayManager.OriginalArtworkCacheFileName("https://example.com/image.").Should().Be("image");
        PosterOverlayManager.OriginalArtworkCacheFileName("https://example.com/" + new string('x', 400) + ".jpg")
            .Should().Be(new string('x', 252) + "…");
    }

    [Theory]
    [InlineData("/api/artwork/custom/media_1_poster.jpg")]
    [InlineData("")]
    [InlineData("http://")]
    public void Anything_that_is_not_a_web_image_has_no_cache_name(string url)
    {
        PosterOverlayManager.OriginalArtworkCacheFileName(url).Should().BeNull();
    }
}

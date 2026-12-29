using Vora.Application.Posters;

namespace Vora.Application.Tests.Posters;

public class PosterOverlayStateTests
{
    private const string Original = "https://image.tmdb.org/t/p/original/a.jpg";

    private static bool HasOverlay(string? posterUrl, string? originalPosterUrl) =>
        new PosterOverlayState(posterUrl, originalPosterUrl, DateTime.UtcNow, 1).HasOverlay;

    [Fact]
    public void An_overlay_address_over_its_original_is_an_overlay() =>
        HasOverlay("/api/artwork/custom/1_overlay_abc.jpg", Original).Should().BeTrue();

    [Theory]
    [InlineData("https://image.tmdb.org/t/p/original/b.jpg")]
    [InlineData("/api/artwork/custom/media_1_poster.jpg")]
    [InlineData("/api/artwork/local/1/poster.jpg?v=1")]
    [InlineData(null)]
    public void A_plain_poster_beside_another_original_is_not_an_overlay(string? posterUrl) =>
        HasOverlay(posterUrl, Original).Should().BeFalse();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_poster_with_no_original_is_not_an_overlay(string? originalPosterUrl) =>
        HasOverlay("/api/artwork/custom/1_overlay_abc.jpg", originalPosterUrl).Should().BeFalse();

    [Fact]
    public void A_poster_equal_to_its_original_is_not_an_overlay() =>
        HasOverlay("/api/artwork/custom/1_overlay_abc.jpg", "/api/artwork/custom/1_overlay_abc.jpg").Should().BeFalse();
}

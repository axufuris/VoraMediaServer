using Vora.Application.Posters.Providers;
using Vora.Plugins.Dtos;

namespace Vora.Application.Tests.Posters;

public class BadgeResolverResolutionTests
{
    private static readonly string BasePath = Path.Combine(AppContext.BaseDirectory, "Assets", "Overlays");

    public static TheoryData<string?, string?> EveryResolutionAndPicture()
    {
        var data = new TheoryData<string?, string?>();
        string?[] resolutions = ["4k", "2160p", "1440p", "1080p", "720p", "576p", "540p", "480p", "sd", "360p", null];
        string?[] pictures = [null, "DoVi", "DoVi/HDR10", "DoVi/HDR10+", "HDR10", "HDR10+", "HLG"];
        foreach (var resolution in resolutions)
            foreach (var picture in pictures)
                data.Add(resolution, picture);
        return data;
    }

    private static string? Badge(string? resolution, string? picture) =>
        BadgeResolver.DetermineBadgePath(new OverlayMediaDto { Resolution = resolution, VideoFormat = picture }, "resolution", BasePath);

    [Theory]
    [MemberData(nameof(EveryResolutionAndPicture))]
    public void Every_resolution_and_picture_has_a_badge_to_draw(string? resolution, string? picture)
    {
        if (picture is null && resolution is null or "540p" or "360p") return;

        var path = Badge(resolution, picture);

        path.Should().NotBeNull();
        File.Exists(path).Should().BeTrue(path);
    }

    [Theory]
    [InlineData("1440p", null, "1440p.png")]
    [InlineData("1440p", "HDR10", "1440phdr.png")]
    [InlineData("1440p", "DoVi/HDR10+", "1440pdvhdrplus.png")]
    [InlineData("2160p", "HLG", "4khlg.png")]
    [InlineData("4k", null, "4k.png")]
    [InlineData("480p", "HLG", "480phlg.png")]
    [InlineData("576p", "HLG", "576phlg.png")]
    [InlineData("360p", "HDR10", "hdr.png")]
    public void A_resolution_draws_its_own_badge(string resolution, string? picture, string expected) =>
        Path.GetFileName(Badge(resolution, picture)).Should().Be(expected);

    [Theory]
    [InlineData("360p")]
    [InlineData("540p")]
    [InlineData(null)]
    public void A_resolution_without_a_badge_draws_nothing_in_sdr(string? resolution) =>
        Badge(resolution, null).Should().BeNull();
}

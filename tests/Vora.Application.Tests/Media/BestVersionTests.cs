using Vora.Application.Libraries.ViewModels;
using Vora.Application.Media;
using Vora.Domain.Entities.Media;
using Vora.Plugins;

namespace Vora.Application.Tests.Media;

public class BestVersionTests
{
    private static Movie Film(params string?[] resolutions) =>
        new() { Title = "Film", MediaParts = resolutions.Select(r => new MediaPart { FilePath = $"/{r}.mkv", Resolution = r }).ToList() };

    [Theory]
    [InlineData("2160p", "1080p", "2160p")]
    [InlineData("1080p", "720p", "1440p", "1080p", "1440p")]
    [InlineData("4k", "1080p", "4k")]
    [InlineData("UHD", "1440p", "UHD")]
    [InlineData("8K", "2160p", "8K")]
    [InlineData("480p", "SD", "576p", "576p")]
    [InlineData("1080p", null, "1080p")]
    [InlineData(null, null, null)]
    public void A_title_has_the_resolution_of_its_best_file_in_any_order(params string?[] filesThenExpected)
    {
        var expected = filesThenExpected[^1];
        var files = filesThenExpected[..^1];

        foreach (var order in new[] { files, files.Reverse().ToArray() })
        {
            LibraryItemVM.Projection.Compile()(Film(order)).Resolution.Should().Be(expected);
        }
    }

    [Fact]
    public void The_order_is_the_one_heights_have()
    {
        string[] labels = ["240p", "360p", "SD", "540p", "576p", "720p", "1080p", "1440p", "4k", "2160p", "4320p"];
        var best = BestVersion.Resolution.Compile();

        foreach (var (one, other) in labels.SelectMany(one => labels.Select(other => (one, other))))
        {
            VideoResolution.Height(best(Film(one, other))).Should().Be(Math.Max(VideoResolution.Height(one), VideoResolution.Height(other)));
        }
    }

    [Fact]
    public void A_title_without_files_has_none() => LibraryItemVM.Projection.Compile()(Film()).Resolution.Should().BeNull();
}

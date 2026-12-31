using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Media;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Media;

namespace Vora.Application.Tests.Media;

public class MediaDedupeResolutionGroupTests
{
    private static readonly Guid DuneId = Guid.NewGuid();

    private static Movie Dune(params string?[] resolutions) => new()
    {
        Id = DuneId,
        Title = "Dune",
        LibraryId = Guid.NewGuid(),
        MediaParts = resolutions.Select((resolution, i) => new MediaPart
        {
            FilePath = $"/m/Dune {i}.mkv",
            Resolution = resolution,
            VideoTracks = [new MediaVideoTrack { Codec = "hevc", Width = 3840, Height = 2160, IsDefault = true }]
        }).ToList()
    };

    private static MediaDedupeManager Manager(Movie movie, params string[] ignored)
    {
        var repository = Substitute.For<IMediaDedupeRepository>();
        repository.GetGlobalSettingsAsync().Returns(new MediaDedupeSettings());
        repository.GetAllLibraryOverridesAsync().Returns([]);
        repository.GetMediaItemsWithMultiplePartsAsync().Returns([movie]);
        repository.GetIgnoredGroupsAsync().Returns(ignored.Select(r => new MediaDedupeIgnoredGroup { MediaItemId = movie.Id, Resolution = r }).ToList());
        return new MediaDedupeManager(repository, Substitute.For<IMediaRepository>(), Substitute.For<ITaskQueueManager>(), Substitute.For<Vora.Application.Posters.ISeriesMultiAudioCanvases>(), NullLogger<MediaDedupeManager>.Instance);
    }

    [Theory]
    [InlineData("4k", "2160P")]
    [InlineData("2160p", "2160P")]
    [InlineData("UHD", "2160P")]
    [InlineData("1440p", "1440P")]
    [InlineData("1080p", "1080P")]
    [InlineData(null, MediaDedupeManager.UnknownResolution)]
    [InlineData("", MediaDedupeManager.UnknownResolution)]
    public void A_resolution_groups_under_its_height(string? resolution, string expected) =>
        MediaDedupeManager.GroupKey(resolution).Should().Be(expected);

    [Fact]
    public async Task A_file_named_4k_and_one_measured_at_2160p_are_one_group()
    {
        var groups = await Manager(Dune("4k", "2160p")).GetDuplicateMediaAsync();

        groups.Should().ContainSingle().Which.Resolution.Should().Be("2160P");
        groups[0].Parts.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_4K_file_and_a_1080p_file_from_a_4K_master_are_not_duplicates()
    {
        MediaPart Part(string name, int width, int height)
        {
            MediaVideoTrack[] video = [new() { Codec = "hevc", Width = width, Height = height, IsDefault = true }];
            return new MediaPart { FilePath = name, Resolution = PartResolution.Of(name, video), VideoTracks = video };
        }
        var movie = Dune();
        movie.MediaParts =
        [
            Part("/m/4K/Apollo 13 (1995) {imdb-tt0112384} [Remux-2160p][HDR10][DTS-X 7.1][HEVC]-FraMeSToR.mkv", 3840, 2160),
            Part("/m/1080p/Apollo 13 (1995) {imdb-tt0112384} {edition-Remastered} [4K Remaster][Remux-1080p][DTS-HD MA 5.1][AVC]-FraMeSToR.mkv", 1920, 1080)
        ];

        (await Manager(movie).GetDuplicateMediaAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task A_group_ignored_as_4K_stays_ignored_as_2160p()
    {
        (await Manager(Dune("4k", "2160p"), "4K").GetDuplicateMediaAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Files_without_a_resolution_group_as_unknown()
    {
        (await Manager(Dune(null, null)).GetDuplicateMediaAsync()).Should().ContainSingle().Which.Resolution.Should().Be(MediaDedupeManager.UnknownResolution);
        (await Manager(Dune(null, null), MediaDedupeManager.UnknownResolution).GetDuplicateMediaAsync()).Should().BeEmpty();
    }
}

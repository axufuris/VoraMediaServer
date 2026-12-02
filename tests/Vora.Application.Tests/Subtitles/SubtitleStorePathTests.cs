using Vora.Application.Settings;
using Vora.Application.Subtitles;

namespace Vora.Application.Tests.Subtitles;

// StoragePaths:Subtitles arrived after most servers were already deployed, so an
// unset value is the NORMAL case on an existing install, not an edge one.
// Resolving it to AppContext.BaseDirectory put it at /app/subtitles inside the
// container — part of the read-only image — and every download failed after the
// provider had already charged a unit of the daily quota.
public class SubtitleStorePathTests
{
    // The container runs Linux; the tests run on Windows, where GetDirectoryName
    // normalises separators. Expectations are built with the same primitives as
    // the code so the assertion is about the RESOLUTION, not the separator.
    private static string Expected(string dataDirectory) =>
        Path.Combine(Path.GetDirectoryName(dataDirectory.TrimEnd('/', '\\'))!, "subtitles");

    private static StoragePathsOptions Paths(string? subtitles = null, string? thumbnails = null, string? artwork = null) => new()
    {
        Subtitles = subtitles,
        VideoThumbnails = thumbnails,
        CustomArtwork = artwork,
    };

    [Fact]
    public void An_explicit_setting_is_used_as_given()
    {
        SubtitleStorePath.Resolve(Paths(subtitles: "/app/data/subtitles")).Should().Be("/app/data/subtitles");
    }

    // The fallback lands beside a path the deployment already mounts and already
    // persists, so an existing server gains the feature with no compose change.
    [Fact]
    public void An_unset_path_lands_beside_the_other_data_directories()
    {
        var resolved = SubtitleStorePath.Resolve(Paths(thumbnails: "/app/data/video-thumbnails"));

        resolved.Should().Be(Expected("/app/data/video-thumbnails"));
    }

    [Fact]
    public void Any_configured_data_directory_will_do()
    {
        var resolved = SubtitleStorePath.Resolve(Paths(artwork: "/app/data/custom_artwork"));

        resolved.Should().Be(Expected("/app/data/custom_artwork"));
    }

    // A trailing separator is easy to leave in a compose file and must not make
    // the parent resolve to the directory itself.
    [Fact]
    public void A_trailing_separator_does_not_confuse_the_parent()
    {
        SubtitleStorePath.Resolve(Paths(thumbnails: "/app/data/video-thumbnails/"))
            .Should().Be(Expected("/app/data/video-thumbnails"));
    }

    [Fact]
    public void The_explicit_setting_wins_over_the_fallback()
    {
        var resolved = SubtitleStorePath.Resolve(Paths(subtitles: "/mnt/subs", thumbnails: "/app/data/video-thumbnails"));

        resolved.Should().Be("/mnt/subs");
    }

    // Nothing configured at all still must not land in the app folder itself,
    // which the container cannot write to. The image ships a data folder beside
    // the app, and that is where the mounted volume is.
    [Fact]
    public void With_nothing_configured_it_goes_in_the_data_folder_beside_the_app()
    {
        var app = Path.Combine(Path.GetTempPath(), "vora-subtitle-store");

        SubtitleStorePath.Resolve(Paths(), app).Should().Be(Path.Combine(app, "data", "subtitles"));
    }

    [Fact]
    public void A_folder_configured_for_something_else_still_shows_where_the_data_is()
    {
        var paths = new StoragePathsOptions { UserImages = Path.Combine(Path.GetTempPath(), "vora-data", "users") };
        var app = Path.Combine(Path.GetTempPath(), "vora-subtitle-store");

        SubtitleStorePath.Resolve(paths, app).Should().Be(Path.Combine(Path.GetTempPath(), "vora-data", "subtitles"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_setting_is_treated_as_unset(string configured)
    {
        SubtitleStorePath.Resolve(Paths(subtitles: configured, thumbnails: "/app/data/video-thumbnails"))
            .Should().Be(Expected("/app/data/video-thumbnails"));
    }

    // FFmpeg picks its demuxer partly from the file extension, so the staged
    // download keeps the format the provider reported rather than a neutral
    // suffix it would have to guess at.
    [Theory]
    [InlineData("srt", "srt")]
    [InlineData(".ASS", "ass")]
    [InlineData("vtt", "vtt")]
    [InlineData("sub", "sub")]
    [InlineData("zip", "srt")]
    [InlineData(null, "srt")]
    public void The_staged_download_keeps_a_format_ffmpeg_recognises(string? format, string expected)
    {
        SubtitleSearchManager.NormalizeExtension(format).Should().Be(expected);
    }

    [Theory]
    [InlineData('/')]
    [InlineData('\\')]
    public void A_downloaded_subtitle_path_from_any_server_gives_back_its_place_in_the_store(char separator)
    {
        var item = Guid.Parse("3fa85f64-5717-4562-b3fc-2c963f66afa6");
        var track = Guid.Parse("9b2e1c0d-1111-4222-8333-444455556666");
        var stored = string.Join(separator, "old-server", "subtitles", "3f", "3fa85f6457174562b3fc2c963f66afa6", "9b2e1c0d111142228333444455556666.vtt");

        SubtitleStorePath.TrackSegmentsOf(stored).Should().Equal("3f", "3fa85f6457174562b3fc2c963f66afa6", "9b2e1c0d111142228333444455556666.vtt");
        Path.GetRelativePath("/store", SubtitleStorePath.TrackFile(Paths(subtitles: "/store"), item, track))
            .Should().Be(Path.Combine("3f", "3fa85f6457174562b3fc2c963f66afa6", "9b2e1c0d111142228333444455556666.vtt"));
    }

    [Theory]
    [InlineData("/etc/passwd")]
    [InlineData("/subtitles/3f/3fa85f6457174562b3fc2c963f66afa6/notes.vtt")]
    [InlineData("/subtitles/aa/3fa85f6457174562b3fc2c963f66afa6/9b2e1c0d111142228333444455556666.vtt")]
    [InlineData("/subtitles/3f/3fa85f6457174562b3fc2c963f66afa6/9b2e1c0d111142228333444455556666.srt")]
    [InlineData("/subtitles/3F/3FA85F6457174562B3FC2C963F66AFA6/9b2e1c0d111142228333444455556666.vtt")]
    [InlineData("/subtitles/3f/3fa85f64-5717-4562-b3fc-2c963f66afa6/9b2e1c0d111142228333444455556666.vtt")]
    [InlineData("3fa85f6457174562b3fc2c963f66afa6/9b2e1c0d111142228333444455556666.vtt")]
    [InlineData("/subtitles/3f/3fa85f6457174562b3fc2c963f66afa6/..")]
    public void A_path_not_laid_out_like_the_store_gives_nothing_back(string stored)
    {
        SubtitleStorePath.TrackSegmentsOf(stored).Should().BeNull();
    }
}

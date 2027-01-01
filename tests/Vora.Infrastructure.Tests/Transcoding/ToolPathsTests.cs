using Vora.Transcoding;

namespace Vora.Infrastructure.Tests.Transcoding;

public class ToolPathsTests
{
    private const string AppFolder = @"C:\Program Files\Vora";

    [Theory]
    [InlineData("ffmpeg")]
    [InlineData("ffprobe")]
    [InlineData("comskip")]
    [InlineData("fpcalc")]
    public void Linux_runs_the_tool_by_name_from_the_path(string tool)
    {
        ToolPaths.Find(tool, windows: false, AppFolder, _ => true).Should().Be(tool);
    }

    [Fact]
    public void Windows_runs_the_bundled_tool_when_it_is_there()
    {
        var bundled = Path.Combine(AppFolder, "tools", "ffmpeg.exe");

        ToolPaths.Find("ffmpeg", windows: true, AppFolder, path => path == bundled).Should().Be(bundled);
    }

    [Fact]
    public void Whisper_has_a_folder_of_its_own_on_windows()
    {
        var bundled = Path.Combine(AppFolder, "tools", "whisper", "whisper-cli.exe");

        ToolPaths.Find("whisper/whisper-cli", windows: true, AppFolder, path => path == bundled).Should().Be(bundled);
        ToolPaths.Find("whisper/whisper-cli", windows: false, AppFolder, _ => true).Should().Be("whisper-cli");
        ToolPaths.Find("espeak-ng/espeak-ng", windows: false, AppFolder, _ => true).Should().Be("espeak-ng");
        ToolPaths.Exists("no-such-tool-anywhere").Should().BeFalse();
    }

    [Fact]
    public void Windows_falls_back_to_the_path_when_nothing_is_bundled()
    {
        ToolPaths.Find("comskip", windows: true, AppFolder, _ => false).Should().Be("comskip");
    }

    [Fact]
    public void On_linux_the_properties_are_the_bare_names()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        ToolPaths.Ffmpeg.Should().Be("ffmpeg");
        ToolPaths.Ffprobe.Should().Be("ffprobe");
        ToolPaths.Comskip.Should().Be("comskip");
        ToolPaths.Fpcalc.Should().Be("fpcalc");
    }
}

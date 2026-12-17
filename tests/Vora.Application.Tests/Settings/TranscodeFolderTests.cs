using Vora.Application.Settings;

namespace Vora.Application.Tests.Settings;

public class TranscodeFolderTests
{
    private const string ProgramData = @"C:\ProgramData";
    private static readonly string WindowsDefault = Path.Combine(ProgramData, "Vora", "transcode");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Linux_keeps_the_transcode_folder_for_an_unset_setting(string? configured)
    {
        TranscodeFolder.Resolve(configured, windows: false, programData: string.Empty).Should().Be("/transcode");
    }

    [Theory]
    [InlineData("/transcode")]
    [InlineData("/mnt/fast/transcode")]
    public void Linux_uses_a_set_folder_as_it_is(string configured)
    {
        TranscodeFolder.Resolve(configured, windows: false, programData: string.Empty).Should().Be(configured);
    }

    [Theory]
    [InlineData(@"C:\ProgramData\Vora\transcode")]
    [InlineData(@"D:\Transcode")]
    [InlineData(@"\\nas\scratch")]
    public void Linux_ignores_a_windows_folder_a_restored_backup_brought(string configured)
    {
        TranscodeFolder.Resolve(configured, windows: false, programData: string.Empty).Should().Be("/transcode");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/transcode")]
    public void Windows_moves_an_unset_or_docker_default_folder_under_program_data(string? configured)
    {
        TranscodeFolder.Resolve(configured, windows: true, ProgramData).Should().Be(WindowsDefault);
    }

    [Fact]
    public void Windows_uses_a_folder_the_admin_chose()
    {
        TranscodeFolder.Resolve(@"D:\Transcode", windows: true, ProgramData).Should().Be(@"D:\Transcode");
    }

    [Fact]
    public void The_default_on_this_machine_matches_its_platform()
    {
        if (OperatingSystem.IsWindows())
        {
            TranscodeFolder.Default.Should().EndWith(Path.Combine("Vora", "transcode"));
        }
        else
        {
            TranscodeFolder.Default.Should().Be("/transcode");
        }
    }
}

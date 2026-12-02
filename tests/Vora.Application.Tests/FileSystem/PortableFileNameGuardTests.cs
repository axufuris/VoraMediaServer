namespace Vora.Application.Tests.FileSystem;

public class PortableFileNameGuardTests
{
    private static readonly string[] PlatformCharacterLists = ["GetInvalidFileNameChars", "GetInvalidPathChars"];

    private static DirectoryInfo SourceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && dir.GetDirectories("src").Length == 0) dir = dir.Parent;
        dir.Should().NotBeNull("the test has to be able to find the source tree");
        return new DirectoryInfo(Path.Combine(dir!.FullName, "src"));
    }

    private static List<FileInfo> ScannedFiles() =>
        SourceRoot().GetFiles("*.cs", SearchOption.AllDirectories).Where(file =>
        {
            var path = file.FullName.Replace('\\', '/');
            return !path.Contains("/bin/") && !path.Contains("/obj/") && file.Name != "SafeFileName.cs";
        }).ToList();

    [Fact]
    public void File_names_are_made_with_SafeFileName_and_never_with_the_platform_character_lists()
    {
        var uses = ScannedFiles()
            .SelectMany(file => File.ReadAllLines(file.FullName)
                .Select((line, i) => (File: file, Line: line.Trim(), Number: i + 1)))
            .Where(x => PlatformCharacterLists.Any(name => x.Line.Contains(name, StringComparison.Ordinal)))
            .Select(x => $"{x.File.FullName}:{x.Number}  {x.Line}")
            .ToList();

        uses.Should().BeEmpty(
            "Path.GetInvalidFileNameChars and GetInvalidPathChars answer differently on each operating system (on Linux only '/' and NUL), "
            + "so a name cleaned with them still breaks on Windows and changes when the server moves. "
            + "Use SafeFileName.Make (Vora.Application.FileSystem): it gives the same safe name everywhere and keeps the text readable");
    }

    [Fact]
    public void The_scan_reads_the_server_source()
    {
        ScannedFiles().Select(f => f.Name).Should().Contain(["DvrRecordingService.cs", "PluginManager.cs", "BackupManager.cs"]);
    }
}

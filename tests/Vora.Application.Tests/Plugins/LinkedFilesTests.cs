using Vora.Plugins;

namespace Vora.Application.Tests.Plugins;

public class LinkedFilesTests : IDisposable
{
    private const string NeedsLinks = "A symbolic link on Windows needs Developer Mode or an elevated process.";
    private readonly string _dir = Directory.CreateTempSubdirectory("vora-linked-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string name, int bytes)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    private string Link(string name, string target)
    {
        var link = Path.Combine(_dir, name);
        File.CreateSymbolicLink(link, target);
        return link;
    }

    [Fact]
    public void SizeOnDisk_reads_the_size_of_the_file_a_symlink_points_at()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NeedsLinks);
        var target = Write("release.mkv", 4096);
        var link = Link("Show - S01E01.mkv", target);

        Assert.Equal(4096, LinkedFiles.SizeOnDisk(link));
        Assert.Equal(4096, LinkedFiles.SizeOnDisk(target));
    }

    [Fact]
    public void SizeOnDisk_is_null_for_a_dangling_symlink_or_a_missing_file()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NeedsLinks);
        var link = Link("gone.mkv", Path.Combine(_dir, "nowhere.mkv"));

        Assert.Null(LinkedFiles.SizeOnDisk(link));
        Assert.Null(LinkedFiles.SizeOnDisk(Path.Combine(_dir, "missing.mkv")));
    }

    [Fact]
    public void FinalPath_follows_a_chain_of_links_to_the_file()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NeedsLinks);
        var target = Write("Show S05E05.mp4.mkv", 10);
        var outer = Link("outer.mp4", Link("Show - S05E05.mp4", target));

        Assert.Equal(target, LinkedFiles.FinalPath(outer));
    }

    [Fact]
    public void FinalPath_keeps_a_plain_file_a_dangling_link_and_a_missing_path()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NeedsLinks);
        var plain = Write("plain.mkv", 10);
        var dangling = Link("gone.mkv", Path.Combine(_dir, "nowhere.mkv"));
        var missing = Path.Combine(_dir, "missing.mkv");

        Assert.Equal(plain, LinkedFiles.FinalPath(plain));
        Assert.Equal(dangling, LinkedFiles.FinalPath(dangling));
        Assert.Equal(missing, LinkedFiles.FinalPath(missing));
    }
}

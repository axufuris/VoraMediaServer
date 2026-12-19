using Vora.Plugins;
using Vora.Plugins.Providers.Local;

namespace Vora.Application.Tests.Plugins;

public class ReplacedFileDetectionTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("vora-replaced-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string name, int bytes)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    [Fact]
    public void OnDisk_reads_the_size_of_the_file_a_symlink_points_at()
    {
        if (OperatingSystem.IsWindows()) return;
        var target = Write("release.mkv", 4096);
        var link = Path.Combine(_dir, "Show - S01E01.mkv");
        File.CreateSymbolicLink(link, target);

        Assert.Equal(4096, FileSizes.OnDisk(link));
        Assert.Equal(4096, FileSizes.OnDisk(target));
    }

    [Fact]
    public void OnDisk_is_null_for_a_dangling_symlink_or_a_missing_file()
    {
        if (OperatingSystem.IsWindows()) return;
        var link = Path.Combine(_dir, "gone.mkv");
        File.CreateSymbolicLink(link, Path.Combine(_dir, "nowhere.mkv"));

        Assert.Null(FileSizes.OnDisk(link));
        Assert.Null(FileSizes.OnDisk(Path.Combine(_dir, "missing.mkv")));
    }

    [Fact]
    public void Signature_changes_when_a_symlink_is_pointed_at_another_release()
    {
        if (OperatingSystem.IsWindows()) return;
        var first = Write("a.mkv", 10);
        var second = Write("b.mkv", 10);
        var link = Path.Combine(_dir, "Show - S01E01.mkv");
        File.CreateSymbolicLink(link, first);
        var before = PollingFolderWatcherProvider.Signature(link);

        File.Delete(link);
        File.CreateSymbolicLink(link, second);

        Assert.NotEqual(before, PollingFolderWatcherProvider.Signature(link));
    }

    [Fact]
    public void ReplacedInPlace_reports_only_paths_seen_both_times_with_a_new_signature()
    {
        var previous = new Dictionary<string, string> { ["/tv/a.mkv"] = "->/m/1", ["/tv/b.mkv"] = "->/m/2", ["/tv/gone.mkv"] = "->/m/3" };
        var current = new Dictionary<string, string> { ["/tv/a.mkv"] = "->/m/9", ["/tv/b.mkv"] = "->/m/2", ["/tv/new.mkv"] = "->/m/4" };

        Assert.Equal(new[] { "/tv/a.mkv" }, PollingFolderWatcherProvider.ReplacedInPlace(previous, current));
    }
}

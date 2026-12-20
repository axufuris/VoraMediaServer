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
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A symbolic link on Windows needs Developer Mode or an elevated process.");
        var target = Write("release.mkv", 4096);
        var link = Path.Combine(_dir, "Show - S01E01.mkv");
        File.CreateSymbolicLink(link, target);

        Assert.Equal(4096, FileSizes.OnDisk(link));
        Assert.Equal(4096, FileSizes.OnDisk(target));
    }

    [Fact]
    public void OnDisk_is_null_for_a_dangling_symlink_or_a_missing_file()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A symbolic link on Windows needs Developer Mode or an elevated process.");
        var link = Path.Combine(_dir, "gone.mkv");
        File.CreateSymbolicLink(link, Path.Combine(_dir, "nowhere.mkv"));

        Assert.Null(FileSizes.OnDisk(link));
        Assert.Null(FileSizes.OnDisk(Path.Combine(_dir, "missing.mkv")));
    }

    [Fact]
    public void Signature_changes_when_a_symlink_is_pointed_at_another_release()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A symbolic link on Windows needs Developer Mode or an elevated process.");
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
    public void Signature_changes_when_a_file_is_rewritten_under_the_same_name()
    {
        var path = Write("Movie (2020).mkv", 10);
        File.SetLastWriteTimeUtc(path, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var before = PollingFolderWatcherProvider.Signature(path);

        File.WriteAllBytes(path, new byte[20]);
        File.SetLastWriteTimeUtc(path, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));

        Assert.NotNull(before);
        Assert.NotEqual(before, PollingFolderWatcherProvider.Signature(path));
    }

    [Fact]
    public void Signature_stays_the_same_for_an_untouched_file()
    {
        var path = Write("Movie (2020).mkv", 10);

        Assert.Equal(PollingFolderWatcherProvider.Signature(path), PollingFolderWatcherProvider.Signature(path));
    }

    [Fact]
    public void A_complete_pass_replaces_the_known_signatures()
    {
        var previous = new Dictionary<string, string> { ["/tv/a.mkv"] = "1", ["/tv/gone.mkv"] = "2" };
        var current = new Dictionary<string, string> { ["/tv/a.mkv"] = "3" };

        Assert.Equal(current, PollingFolderWatcherProvider.NextSignatures(previous, current, complete: true));
    }

    [Fact]
    public void An_incomplete_pass_keeps_the_signatures_of_files_it_could_not_see()
    {
        var previous = new Dictionary<string, string> { ["/tv/a.mkv"] = "1", ["/tv/unreadable/b.mkv"] = "2" };
        var current = new Dictionary<string, string> { ["/tv/a.mkv"] = "3" };

        var next = PollingFolderWatcherProvider.NextSignatures(previous, current, complete: false);

        Assert.Equal("3", next["/tv/a.mkv"]);
        Assert.Equal("2", next["/tv/unreadable/b.mkv"]);
        Assert.Equal("1", previous["/tv/a.mkv"]);
    }

    [Fact]
    public void ReplacedInPlace_reports_only_paths_seen_both_times_with_a_new_signature()
    {
        var previous = new Dictionary<string, string> { ["/tv/a.mkv"] = "->/m/1", ["/tv/b.mkv"] = "->/m/2", ["/tv/gone.mkv"] = "->/m/3" };
        var current = new Dictionary<string, string> { ["/tv/a.mkv"] = "->/m/9", ["/tv/b.mkv"] = "->/m/2", ["/tv/new.mkv"] = "->/m/4" };

        Assert.Equal(new[] { "/tv/a.mkv" }, PollingFolderWatcherProvider.ReplacedInPlace(previous, current));
    }
}

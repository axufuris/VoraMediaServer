using Vora.Application.Libraries;
using Vora.Application.Media.Dtos;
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

    private static Dictionary<string, string> Signatures(params (string File, string Signature)[] entries) =>
        entries.ToDictionary(e => e.File, e => e.Signature, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void A_changed_file_is_reported_only_once_it_looks_the_same_on_two_passes()
    {
        var known = Signatures(("/tv/a.mkv", "10@1"), ("/tv/b.mkv", "10@1"));

        var copying = PollingFolderWatcherProvider.Settle(known, Signatures(), Signatures(("/tv/a.mkv", "20@2"), ("/tv/b.mkv", "10@1")), complete: true);
        Assert.Empty(copying.Replaced);
        Assert.Equal("10@1", copying.Known["/tv/a.mkv"]);

        var stillCopying = PollingFolderWatcherProvider.Settle(copying.Known, copying.Settling, Signatures(("/tv/a.mkv", "30@3"), ("/tv/b.mkv", "10@1")), complete: true);
        Assert.Empty(stillCopying.Replaced);

        var done = PollingFolderWatcherProvider.Settle(stillCopying.Known, stillCopying.Settling, Signatures(("/tv/a.mkv", "30@3"), ("/tv/b.mkv", "10@1")), complete: true);
        Assert.Equal(["/tv/a.mkv"], done.Replaced);
        Assert.Equal("30@3", done.Known["/tv/a.mkv"]);
        Assert.Empty(done.Settling);

        var after = PollingFolderWatcherProvider.Settle(done.Known, done.Settling, Signatures(("/tv/a.mkv", "30@3"), ("/tv/b.mkv", "10@1")), complete: true);
        Assert.Empty(after.Replaced);
    }

    [Fact]
    public void New_and_gone_files_are_never_reported_as_replaced()
    {
        var known = Signatures(("/tv/a.mkv", "->/m/1"), ("/tv/gone.mkv", "->/m/3"));

        var next = PollingFolderWatcherProvider.Settle(known, Signatures(), Signatures(("/tv/a.mkv", "->/m/1"), ("/tv/new.mkv", "->/m/4")), complete: true);

        Assert.Empty(next.Replaced);
        Assert.Equal(["/tv/a.mkv", "/tv/new.mkv"], next.Known.Keys.Order());
    }

    [Fact]
    public void An_incomplete_pass_keeps_what_it_could_not_see()
    {
        var known = Signatures(("/tv/a.mkv", "1"), ("/tv/unreadable/b.mkv", "2"));
        var settling = Signatures(("/tv/unreadable/b.mkv", "5"));

        var next = PollingFolderWatcherProvider.Settle(known, settling, Signatures(("/tv/a.mkv", "1")), complete: false);

        Assert.Equal("2", next.Known["/tv/unreadable/b.mkv"]);
        Assert.Equal("5", next.Settling["/tv/unreadable/b.mkv"]);
        Assert.Empty(next.Replaced);
    }

    [Fact]
    public void A_complete_pass_forgets_files_that_are_gone()
    {
        var next = PollingFolderWatcherProvider.Settle(Signatures(("/tv/gone.mkv", "1")), Signatures(("/tv/gone.mkv", "2")), Signatures(), complete: true);

        Assert.Empty(next.Known);
        Assert.Empty(next.Settling);
    }

    [Fact]
    public void Signature_from_a_listing_matches_the_one_read_by_path()
    {
        var path = Write("Movie (2020).mkv", 10);

        var listed = new DirectoryInfo(_dir).EnumerateFiles().Single();

        Assert.Equal(PollingFolderWatcherProvider.Signature(path), PollingFolderWatcherProvider.Signature(listed));
    }

    private static PartFileStateDto Part(string path, long? size, bool analyzed) =>
        new() { PartId = Guid.NewGuid(), FilePath = path, FileSizeBytes = size, LastAnalyzedAt = analyzed ? DateTime.UtcNow : null };

    [Fact]
    public void A_video_file_counts_as_changed_only_after_it_was_analyzed()
    {
        var path = Write("Movie (2020).mkv", 20);
        var file = new FileInfo(path);

        Assert.Equal((ChangedFileCheck.FileState.Changed, 20L), ChangedFileCheck.Compare(Part(path, 10, analyzed: true), file, music: false));
        Assert.Equal(ChangedFileCheck.FileState.Unchanged, ChangedFileCheck.Compare(Part(path, 10, analyzed: false), file, music: false).State);
        Assert.Equal(ChangedFileCheck.FileState.Unchanged, ChangedFileCheck.Compare(Part(path, 20, analyzed: true), file, music: false).State);
    }

    [Fact]
    public void A_music_file_with_a_new_size_is_changed_and_one_with_no_size_only_gets_its_size()
    {
        var path = Write("01 - Song.flac", 20);
        var file = new FileInfo(path);

        Assert.Equal(ChangedFileCheck.FileState.Changed, ChangedFileCheck.Compare(Part(path, 10, analyzed: false), file, music: true).State);
        Assert.Equal((ChangedFileCheck.FileState.SizeFromLink, 20L), ChangedFileCheck.Compare(Part(path, null, analyzed: false), file, music: true));
    }

    [Fact]
    public void A_linked_music_file_stored_with_the_links_own_length_only_gets_its_real_size()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A symbolic link on Windows needs Developer Mode or an elevated process.");
        var target = Write("release.flac", 4096);
        var link = Path.Combine(_dir, "01 - Song.flac");
        File.CreateSymbolicLink(link, target);
        var file = new FileInfo(link);

        Assert.Equal((ChangedFileCheck.FileState.SizeFromLink, 4096L), ChangedFileCheck.Compare(Part(link, file.Length, analyzed: false), file, music: true));
        Assert.Equal(ChangedFileCheck.FileState.Changed, ChangedFileCheck.Compare(Part(link, 1000, analyzed: false), file, music: true).State);
    }

    [Fact]
    public void A_file_behind_a_link_that_was_replaced_is_found_although_the_link_is_the_same()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A symbolic link on Windows needs Developer Mode or an elevated process.");
        var target = Write("release.mkv", 10);
        var link = Path.Combine(_dir, "Movie (2020).mkv");
        File.CreateSymbolicLink(link, target);
        var signatureBefore = PollingFolderWatcherProvider.Signature(link);

        File.WriteAllBytes(target, new byte[30]);

        Assert.Equal(signatureBefore, PollingFolderWatcherProvider.Signature(link));
        Assert.Equal((ChangedFileCheck.FileState.Changed, 30L), ChangedFileCheck.Compare(Part(link, 10, analyzed: true), new FileInfo(link), music: false));
    }
}

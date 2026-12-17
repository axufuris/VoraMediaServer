using System.Text.Json;
using Vora.Application.Backups;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Backups;

public class BackupFoldersTests
{
    private sealed class JsonFiles : IBackupReader
    {
        private readonly Dictionary<string, string> _files;

        public JsonFiles(Dictionary<string, string> files) => _files = files;

        public BackupPathMap Paths => BackupPathMap.None;

        public Task<T?> ReadJsonAsync<T>(string path, CancellationToken ct) =>
            Task.FromResult(_files.TryGetValue(path, out var json) ? JsonSerializer.Deserialize<T>(json) : default);

        public Task<byte[]?> ReadBytesAsync(string path, CancellationToken ct) => Task.FromResult<byte[]?>(null);

        public void BeginSection(string sectionKey) { }

        public void EndSection() { }
    }

    private static JsonFiles DockerBackup() => new(new Dictionary<string, string>
    {
        ["library.definitions/libraries.json"] = JsonSerializer.Serialize(new object[]
        {
            new { Name = "Movies", Type = (int)LibraryType.Movie, FolderPaths = new[] { "/media/Movies", "/media/4K Movies" } },
            new { Name = "TV Shows", Type = (int)LibraryType.TvShow, FolderPaths = new[] { "/media/TV" } },
            new { Name = "Concerts", Type = (int)LibraryType.Movie, FolderPaths = new[] { "/media/Movies" } }
        }),
        ["settings.server/rows.json"] = JsonSerializer.Serialize(new object[]
        {
            new
            {
                DvrStoragePath = "/recordings",
                TranscoderTempDirectory = "/transcode",
                BackupConfigurationJson = JsonSerializer.Serialize(new BackupSettings { OverrideDirectory = "/backups" })
            }
        })
    });

    private static readonly LibraryFoldersHere[] WindowsLibraries =
    {
        new("movies", LibraryType.Movie, new[] { @"D:\Media\4K Movies", @"D:\Media\Movies" }),
        new("TV Shows", LibraryType.TvShow, new[] { @"E:\Shows" })
    };

    [Fact]
    public async Task Every_folder_is_listed_once_with_what_uses_it()
    {
        var folders = await BackupFolders.ReadAsync(DockerBackup(), WindowsLibraries, _ => false, TestContext.Current.CancellationToken);

        folders.Select(f => f.Path).Should().Equal("/media/Movies", "/media/4K Movies", "/media/TV", "/recordings", "/backups");
        folders[0].UsedBy.Should().Equal("Library Movies", "Library Concerts");
        folders[3].UsedBy.Should().Equal("DVR recordings");
        folders[4].UsedBy.Should().Equal("Backups folder");
    }

    [Fact]
    public async Task A_library_with_the_same_name_and_type_here_suggests_its_folders()
    {
        var folders = await BackupFolders.ReadAsync(DockerBackup(), WindowsLibraries, _ => false, TestContext.Current.CancellationToken);

        folders.Single(f => f.Path == "/media/Movies").Suggested.Should().Be(@"D:\Media\Movies");
        folders.Single(f => f.Path == "/media/4K Movies").Suggested.Should().Be(@"D:\Media\4K Movies");
        folders.Single(f => f.Path == "/media/TV").Suggested.Should().Be(@"E:\Shows");
        folders.Single(f => f.Path == "/recordings").Suggested.Should().BeNull();
    }

    [Fact]
    public async Task A_folder_this_server_can_see_needs_no_suggestion()
    {
        var folders = await BackupFolders.ReadAsync(DockerBackup(), WindowsLibraries, path => path == "/media/TV", TestContext.Current.CancellationToken);

        var shows = folders.Single(f => f.Path == "/media/TV");
        shows.ExistsHere.Should().BeTrue();
        shows.Suggested.Should().BeNull();
    }

    [Fact]
    public async Task A_backup_without_libraries_or_settings_lists_nothing()
    {
        var folders = await BackupFolders.ReadAsync(new JsonFiles(new Dictionary<string, string>()), WindowsLibraries, _ => false, TestContext.Current.CancellationToken);

        folders.Should().BeEmpty();
    }
}

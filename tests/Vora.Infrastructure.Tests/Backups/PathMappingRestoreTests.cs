using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Vora.Application.Backups;
using Vora.Application.Settings;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Webhooks;
using Vora.Infrastructure.Backups.Sections;

namespace Vora.Infrastructure.Tests.Backups;

public sealed class PathMappingRestoreTests
{
    private const string DockerFile = "/media/Movies/Birthday 2019/Birthday 2019.mp4";
    private const string WindowsFile = @"D:\Media\Movies\Birthday 2019\Birthday 2019.mp4";

    private static readonly BackupPathMap DockerToWindows = new(new[] { new BackupPathMapping { From = "/media", To = @"D:\Media" } });

    private static MediaEditsBackupSection EditsSection(BackupTestWorld world) =>
        new(world.Db, world.References, Options.Create(new StoragePathsOptions { Subtitles = Path.Combine(Path.GetTempPath(), "vora-unused-subtitles") }));

    private static async Task<BackupTestWorld> WindowsTargetAsync()
    {
        var target = BackupTestWorld.RebuiltTarget();
        var ct = TestContext.Current.CancellationToken;
        foreach (var library in await target.Db.MediaLibraries.ToListAsync(ct))
        {
            library.FolderPaths = new List<string> { @"D:\Media\" + library.Name };
        }
        target.Db.MediaParts.Add(new MediaPart { FilePath = WindowsFile, MediaItemId = target.HomeVideo });
        await target.Db.SaveChangesAsync(ct);
        target.Db.ChangeTracker.Clear();
        return target;
    }

    private static async Task<BackupTestWorld> DockerSourceWithRetitledHomeVideoAsync()
    {
        var source = BackupTestWorld.Source();
        var ct = TestContext.Current.CancellationToken;
        source.Db.MediaParts.Add(new MediaPart { FilePath = DockerFile, MediaItemId = source.HomeVideo });
        var video = await source.Db.MediaItems.SingleAsync(m => m.Id == source.HomeVideo, ct);
        video.Title = "Ella's fifth birthday";
        video.LockedFields = new List<string> { nameof(MediaItem.Title) };
        await source.Db.SaveChangesAsync(ct);
        source.Db.ChangeTracker.Clear();
        return source;
    }

    [Fact]
    public async Task Mapped_library_folders_replace_the_backups_own()
    {
        using var source = BackupTestWorld.Source();
        using var target = await WindowsTargetAsync();
        var ct = TestContext.Current.CancellationToken;

        var (_, result) = await BackupTestWorld.CopyAsync(new LibraryDefinitionsBackupSection(source.Db), new LibraryDefinitionsBackupSection(target.Db), paths: DockerToWindows);

        (await target.Db.MediaLibraries.AsNoTracking().SingleAsync(l => l.Name == "Movies", ct)).FolderPaths.Should().Equal(@"D:\Media\Movies");
        (await target.Db.MediaLibraries.AsNoTracking().SingleAsync(l => l.Name == "TV Shows", ct)).FolderPaths.Should().Equal(@"D:\Media\TV Shows");
        result.Warnings.Should().NotContain(w => w.Contains("/media/"));
    }

    [Fact]
    public async Task Without_a_mapping_the_backups_folders_are_restored_as_written()
    {
        using var source = BackupTestWorld.Source();
        using var target = await WindowsTargetAsync();
        var ct = TestContext.Current.CancellationToken;

        await BackupTestWorld.CopyAsync(new LibraryDefinitionsBackupSection(source.Db), new LibraryDefinitionsBackupSection(target.Db));

        (await target.Db.MediaLibraries.AsNoTracking().SingleAsync(l => l.Name == "Movies", ct)).FolderPaths.Should().Equal("/media/Movies");
    }

    [Fact]
    public async Task An_edit_found_only_by_its_file_follows_the_mapping()
    {
        using var source = await DockerSourceWithRetitledHomeVideoAsync();
        using var target = await WindowsTargetAsync();
        var ct = TestContext.Current.CancellationToken;

        await BackupTestWorld.CopyAsync(EditsSection(source), EditsSection(target), paths: DockerToWindows);

        (await target.Db.MediaItems.AsNoTracking().SingleAsync(m => m.Id == target.HomeVideo, ct)).Title.Should().Be("Ella's fifth birthday");
    }

    [Fact]
    public async Task Without_the_mapping_the_same_edit_is_skipped()
    {
        using var source = await DockerSourceWithRetitledHomeVideoAsync();
        using var target = await WindowsTargetAsync();
        var ct = TestContext.Current.CancellationToken;

        var (_, result) = await BackupTestWorld.CopyAsync(EditsSection(source), EditsSection(target));

        (await target.Db.MediaItems.AsNoTracking().SingleAsync(m => m.Id == target.HomeVideo, ct)).Title.Should().Be("Birthday 2019");
        result.Warnings.Should().Contain(w => w.Contains("edited title was skipped"));
    }

    [Fact]
    public async Task The_dvr_and_backups_folders_in_server_settings_follow_the_mapping()
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        var ct = TestContext.Current.CancellationToken;
        var map = new BackupPathMap(new[]
        {
            new BackupPathMapping { From = "/recordings", To = @"E:\Vora DVR" },
            new BackupPathMapping { From = "/backups", To = @"E:\Vora Backups" }
        });
        source.Db.ServerSettings.Add(new ServerSetting
        {
            Id = "GLOBAL_SETTINGS",
            DvrStoragePath = "/recordings/tv",
            BackupConfigurationJson = JsonSerializer.Serialize(new BackupSettings { OverrideDirectory = "/backups", MaxToKeep = 4 })
        });
        await source.Db.SaveChangesAsync(ct);

        await BackupTestWorld.CopyAsync(new ServerSettingsBackupSection(source.Db), new ServerSettingsBackupSection(target.Db), paths: map);

        var restored = await target.Db.ServerSettings.AsNoTracking().SingleAsync(ct);
        restored.DvrStoragePath.Should().Be(@"E:\Vora DVR\tv");
        restored.TranscoderTempDirectory.Should().Be("/transcode");
        var backups = JsonSerializer.Deserialize<BackupSettings>(restored.BackupConfigurationJson ?? "{}");
        backups?.OverrideDirectory.Should().Be(@"E:\Vora Backups");
        backups?.MaxToKeep.Should().Be(4);
    }

    [Fact]
    public async Task A_webhook_keeps_the_apps_side_and_maps_this_servers_side()
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        var ct = TestContext.Current.CancellationToken;
        source.Db.WebhookConnections.Add(new WebhookConnection { Name = "Sonarr", ProviderId = "sonarr", PathMappings = "/tv => /media/TV Shows\n/data/films=>/srv/films" });
        await source.Db.SaveChangesAsync(ct);

        await BackupTestWorld.CopyAsync(new WebhookConnectionsBackupSection(source.Db), new WebhookConnectionsBackupSection(target.Db), paths: DockerToWindows);

        (await target.Db.WebhookConnections.AsNoTracking().SingleAsync(ct)).PathMappings
            .Should().Be("/tv => D:\\Media\\TV Shows\n/data/films => /srv/films");
    }
}

using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Backups;
using Vora.Application.Backups.ViewModels;

namespace Vora.Application.Tests.Backups;

public sealed class BackupManagerFileTests : IDisposable
{
    private sealed class FixedClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 1, 9, 30, 15, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-backups-" + Guid.NewGuid().ToString("N"));
    private readonly FixedClock _clock = new();
    private readonly BackupSettings _settings = new() { MaxToKeep = 10 };

    private string Backups => Path.Combine(_root, "backups");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private BackupManager NewManager()
    {
        _settings.OverrideDirectory = Backups;
        var store = Substitute.For<IBackupSettingsStore>();
        store.GetAsync(Arg.Any<CancellationToken>()).Returns(_settings);
        var scopes = new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        return new BackupManager(scopes, store, Substitute.For<IBackupSizeEstimator>(), new BackupManagerOptions { DefaultDirectory = Backups }, _clock, NullLogger<BackupManager>.Instance);
    }

    private static async Task<MemoryStream> BackupZipAsync(DateTime createdAtUtc, string reason = "manual")
    {
        var zip = new MemoryStream();
        using (var writer = new ZipBackupWriter(zip))
        {
            await writer.WriteManifestAsync(new BackupManifest { CreatedAtUtc = createdAtUtc, Reason = reason }, TestContext.Current.CancellationToken);
        }
        zip.Position = 0;
        return zip;
    }

    private static async Task<string> WriteBackupAsync(string directory, string fileName, DateTime createdAtUtc)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, fileName);
        await using var zip = await BackupZipAsync(createdAtUtc);
        await File.WriteAllBytesAsync(path, zip.ToArray(), TestContext.Current.CancellationToken);
        return path;
    }

    [Theory]
    [InlineData("my-backup.zip", "vora-backup-20261201-093015-uploaded-my-backup.zip", "my-backup")]
    [InlineData(@"C:\fakepath\Before the move.ZIP", "vora-backup-20261201-093015-uploaded-Before the move.zip", "Before the move")]
    [InlineData("a..b.zip", "vora-backup-20261201-093015-uploaded-a\u2024.b.zip", "a\u2024.b")]
    [InlineData("CON.zip", "vora-backup-20261201-093015-uploaded-CON_.zip", "CON_")]
    [InlineData(".zip", "vora-backup-20261201-093015-uploaded.zip", null)]
    [InlineData(" . .zip", "vora-backup-20261201-093015-uploaded.zip", null)]
    [InlineData(null, "vora-backup-20261201-093015-uploaded.zip", null)]
    public async Task An_upload_keeps_the_name_it_was_given_and_stays_in_the_list(string? original, string stored, string? shown)
    {
        var manager = NewManager();
        var madeAt = new DateTime(2025, 6, 1, 3, 0, 0, DateTimeKind.Utc);
        var ct = TestContext.Current.CancellationToken;

        var uploaded = await manager.UploadBackupAsync(await BackupZipAsync(madeAt, "scheduled"), original, ct);

        uploaded.FileName.Should().Be(stored);
        uploaded.DisplayName.Should().Be(shown);
        uploaded.CreatedAtUtc.Should().Be(madeAt);
        uploaded.Reason.Should().Be("scheduled");
        File.Exists(Path.Combine(Backups, stored)).Should().BeTrue();
        var listed = (await manager.ListBackupsAsync(ct)).Should().ContainSingle().Subject;
        listed.FileName.Should().Be(stored);
        listed.DisplayName.Should().Be(shown);
        (await manager.GetManifestAsync(stored, ct)).Should().NotBeNull();
    }

    [Fact]
    public async Task A_unicode_upload_name_is_listed_downloaded_and_deleted_by_the_name_it_was_stored_under()
    {
        var manager = NewManager();
        var ct = TestContext.Current.CancellationToken;
        var zip = await BackupZipAsync(new DateTime(2025, 6, 1, 3, 0, 0, DateTimeKind.Utc));
        var bytes = zip.ToArray();

        var uploaded = await manager.UploadBackupAsync(zip, "Sauvegarde été: 日本語 🎬 <final>.zip", ct);

        uploaded.FileName.Should().Be("vora-backup-20261201-093015-uploaded-Sauvegarde été\uFF1A 日本語 🎬 \uFF1Cfinal\uFF1E.zip");
        uploaded.DisplayName.Should().Be("Sauvegarde été\uFF1A 日本語 🎬 \uFF1Cfinal\uFF1E");
        (await manager.ListBackupsAsync(ct)).Select(b => b.DisplayName).Should().Equal(uploaded.DisplayName);
        await using (var download = await manager.OpenBackupStreamAsync(uploaded.FileName, ct))
        {
            using var copy = new MemoryStream();
            await download.CopyToAsync(copy, ct);
            copy.ToArray().Should().Equal(bytes);
        }
        await manager.DeleteBackupAsync(uploaded.FileName, ct);
        Directory.EnumerateFileSystemEntries(Backups).Should().BeEmpty();
    }

    [Fact]
    public async Task Uploads_with_the_same_name_in_the_same_second_get_names_of_their_own()
    {
        var manager = NewManager();
        var madeAt = new DateTime(2025, 6, 1, 3, 0, 0, DateTimeKind.Utc);
        var ct = TestContext.Current.CancellationToken;

        var first = await manager.UploadBackupAsync(await BackupZipAsync(madeAt), "nightly.zip", ct);
        var second = await manager.UploadBackupAsync(await BackupZipAsync(madeAt), "nightly.zip", ct);
        var third = await manager.UploadBackupAsync(await BackupZipAsync(madeAt), "nightly.zip", ct);

        first.FileName.Should().Be("vora-backup-20261201-093015-uploaded-nightly.zip");
        second.FileName.Should().Be("vora-backup-20261201-093015-uploaded-nightly (2).zip");
        third.FileName.Should().Be("vora-backup-20261201-093015-uploaded-nightly (3).zip");
        second.DisplayName.Should().Be("nightly (2)");
        (await manager.ListBackupsAsync(ct)).Select(b => b.FileName)
            .Should().BeEquivalentTo(first.FileName, second.FileName, third.FileName);
    }

    [Fact]
    public async Task An_upload_that_is_not_a_backup_is_removed()
    {
        var manager = NewManager();
        var notABackup = new MemoryStream();
        using (var writer = new ZipBackupWriter(notABackup))
        {
            await writer.WriteJsonAsync("notes.json", new[] { "hello" }, TestContext.Current.CancellationToken);
        }
        notABackup.Position = 0;

        var upload = () => manager.UploadBackupAsync(notABackup, "notes.zip", TestContext.Current.CancellationToken);

        await upload.Should().ThrowAsync<InvalidOperationException>();
        Directory.EnumerateFileSystemEntries(Backups).Should().BeEmpty();
    }

    [Theory]
    [InlineData("my-backup.zip")]
    [InlineData("../vora-backup-20240101-000000.zip")]
    [InlineData(@"..\vora-backup-20240101-000000.zip")]
    [InlineData("vora-backup-../vora-backup-20240101-000000.zip")]
    [InlineData("vora-backup-20261130-120000.zip\n")]
    [InlineData("vora-backup-2026\u00011130-120000.zip")]
    [InlineData("VORA-BACKUP-20261130-120000.ZIP")]
    [InlineData("vora-backup-20261130-120000.zip.tmp")]
    [InlineData("vora-backup-20261130-120000.zip ")]
    [InlineData("vora-backup-a:b.zip")]
    [InlineData("vora-backup-..zip")]
    [InlineData("vora-backup-x..\\..\\vora-backup-20240101-000000.zip")]
    [InlineData("")]
    public async Task Only_safe_backup_names_inside_the_folder_are_found(string fileName)
    {
        var manager = NewManager();
        await WriteBackupAsync(Backups, "vora-backup-20261130-120000.zip", DateTime.UtcNow);
        await WriteBackupAsync(Backups, "vora-backup-20261130-120000.zip.tmp", DateTime.UtcNow);
        await WriteBackupAsync(Backups, "my-backup.zip", DateTime.UtcNow);
        var outside = await WriteBackupAsync(_root, "vora-backup-20240101-000000.zip", DateTime.UtcNow);
        var ct = TestContext.Current.CancellationToken;

        (await manager.GetManifestAsync(fileName, ct)).Should().BeNull();
        (await manager.RestoreBackupAsync(fileName, new RestoreBackupRequest(), null, ct)).Error.Should().Be("Backup file not found.");
        var open = () => manager.OpenBackupStreamAsync(fileName, ct);
        await open.Should().ThrowAsync<FileNotFoundException>();
        await manager.DeleteBackupAsync(fileName, ct);

        File.Exists(outside).Should().BeTrue();
        Directory.EnumerateFiles(Backups).Select(Path.GetFileName)
            .Should().BeEquivalentTo("vora-backup-20261130-120000.zip", "vora-backup-20261130-120000.zip.tmp", "my-backup.zip");
        (await manager.ListBackupsAsync(ct)).Select(b => b.FileName).Should().Equal("vora-backup-20261130-120000.zip");
        (await manager.GetManifestAsync("vora-backup-20261130-120000.zip", ct)).Should().NotBeNull();
    }

    [Fact]
    public async Task Pruning_keeps_the_backups_with_the_newest_time_in_their_names()
    {
        _settings.MaxToKeep = 3;
        var manager = NewManager();
        var newestNamed = await WriteBackupAsync(Backups, "vora-backup-20261130-030000.zip", DateTime.UtcNow);
        var unstamped = await WriteBackupAsync(Backups, "vora-backup-copied.zip", DateTime.UtcNow);
        var middle = await WriteBackupAsync(Backups, "vora-backup-20261129-030000.zip", DateTime.UtcNow);
        var oldestNamed = await WriteBackupAsync(Backups, "vora-backup-20261128-030000.zip", DateTime.UtcNow);
        var oldUpload = await WriteBackupAsync(Backups, "vora-backup-20200101-000000-uploaded-before the move.zip", DateTime.UtcNow);
        var oldUnnamedUpload = await WriteBackupAsync(Backups, "vora-backup-20200101-000000-uploaded (2).zip", DateTime.UtcNow);
        File.SetLastWriteTimeUtc(oldUpload, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(oldUnnamedUpload, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(newestNamed, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(unstamped, new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(middle, new DateTime(2026, 11, 30, 23, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(oldestNamed, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));

        var created = await manager.CreateBackupAsync("manual", TestContext.Current.CancellationToken);

        created.DisplayName.Should().BeNull();
        Directory.EnumerateFiles(Backups).Select(Path.GetFileName).Should().BeEquivalentTo(
            created.FileName, "vora-backup-20261130-030000.zip", "vora-backup-copied.zip",
            "vora-backup-20200101-000000-uploaded-before the move.zip", "vora-backup-20200101-000000-uploaded (2).zip");
    }

    [Fact]
    public async Task Backup_names_use_gregorian_digits_whatever_the_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("th-TH");
            var manager = NewManager();
            var unreadable = Path.Combine(Backups, "vora-backup-20261115-080000.zip");
            Directory.CreateDirectory(Backups);
            await File.WriteAllTextAsync(unreadable, "not a zip", TestContext.Current.CancellationToken);
            File.SetLastWriteTimeUtc(unreadable, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

            var created = await manager.CreateBackupAsync("manual", TestContext.Current.CancellationToken);
            var listed = await manager.ListBackupsAsync(TestContext.Current.CancellationToken);

            created.FileName.Should().Be("vora-backup-20261201-093015.zip");
            listed.Select(b => b.FileName).Should().Equal(created.FileName, "vora-backup-20261115-080000.zip");
            var broken = listed.Single(b => b.FileName == "vora-backup-20261115-080000.zip");
            broken.ManifestReadable.Should().BeFalse();
            broken.CreatedAtUtc.Should().Be(new DateTime(2026, 11, 15, 8, 0, 0, DateTimeKind.Utc));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}

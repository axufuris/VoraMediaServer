using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Backups;
using Vora.Application.Backups.ViewModels;
using Vora.Application.Posters;
using Vora.Application.Tasks;

namespace Vora.Application.Tests.Backups;

public sealed class BackupRestoreOverlayTests : IDisposable
{
    private const string FileName = "vora-backup-20261201-093015.zip";

    private sealed class EmptySection(string key) : IBackupSection
    {
        public string Key => key;
        public string DisplayName => key;
        public BackupSectionGroup Group => BackupSectionGroup.Templates;
        public bool RequiresExplicitConfirm => false;
        public bool CanGrowLarge => false;
        public string? DestructiveWarning => null;

        public Task WriteAsync(IBackupWriter writer, CancellationToken ct) => Task.CompletedTask;

        public Task<BackupSectionImportResult> ReadAsync(IBackupReader reader, CancellationToken ct) => Task.FromResult(new BackupSectionImportResult());
    }

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-backup-overlays-" + Guid.NewGuid().ToString("N"));
    private readonly IOverlayTemplateRepository _templates = Substitute.For<IOverlayTemplateRepository>();
    private readonly ISeriesMultiAudioCanvases _canvases = Substitute.For<ISeriesMultiAudioCanvases>();
    private readonly ITaskQueueManager _queue = Substitute.For<ITaskQueueManager>();

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private async Task<RestoreBackupResult> RestoreAsync(string sectionKey)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(_root);
        await using (var file = File.Create(Path.Combine(_root, FileName)))
        using (var writer = new ZipBackupWriter(file))
        {
            await writer.WriteManifestAsync(new BackupManifest { CreatedAtUtc = new DateTime(2026, 12, 1, 9, 30, 15, DateTimeKind.Utc), Reason = "manual" }, cancellationToken);
        }

        var store = Substitute.For<IBackupSettingsStore>();
        store.GetAsync(Arg.Any<CancellationToken>()).Returns(new BackupSettings { MaxToKeep = 10, OverrideDirectory = _root });
        var services = new ServiceCollection()
            .AddScoped<IBackupSection>(_ => new EmptySection(sectionKey))
            .AddSingleton(_templates)
            .AddSingleton(_canvases)
            .AddSingleton(_queue)
            .BuildServiceProvider();
        var manager = new BackupManager(services.GetRequiredService<IServiceScopeFactory>(), store, Substitute.For<IBackupSizeEstimator>(), new BackupManagerOptions { DefaultDirectory = _root }, TimeProvider.System, NullLogger<BackupManager>.Instance);

        return await manager.RestoreBackupAsync(FileName, new RestoreBackupRequest { SectionKeys = [sectionKey] }, null, cancellationToken);
    }

    [Fact]
    public async Task Restoring_the_overlay_templates_counts_them_as_changed_and_queues_every_librarys_overlays()
    {
        var result = await RestoreAsync(BackupManager.OverlayTemplatesKey);

        result.Success.Should().BeTrue();
        Received.InOrder(() =>
        {
            _templates.MarkAllTemplatesChangedAsync();
            _canvases.Forget();
            _queue.QueueGenerateLibraryPosterOverlays(Guid.Empty);
        });
    }

    [Fact]
    public async Task Restoring_other_templates_leaves_the_posters_alone()
    {
        var result = await RestoreAsync("templates.email");

        result.Success.Should().BeTrue();
        await _templates.DidNotReceive().MarkAllTemplatesChangedAsync();
        _canvases.DidNotReceive().Forget();
        _queue.DidNotReceiveWithAnyArgs().QueueGenerateLibraryPosterOverlays(default);
    }
}

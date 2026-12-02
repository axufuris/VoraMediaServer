using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.DependencyInjection;
using Vora.Infrastructure.Backups.Sections;

namespace Vora.Infrastructure.Tests.Backups;

public sealed class DataProtectionKeysRestoreTests : IDisposable
{
    private const string Key = "settings.data-protection";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-dp-" + Guid.NewGuid().ToString("N"));

    private string SourceKeys => Path.Combine(_root, "source", "dp-keys");
    private string TargetKeys => Path.Combine(_root, "target", "dp-keys");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private void WriteRealKeyRing()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(SourceKeys));
        using var provider = services.BuildServiceProvider();
        var keys = provider.GetRequiredService<IKeyManager>();
        var now = DateTimeOffset.UtcNow;
        var first = keys.CreateNewKey(now, now.AddDays(90));
        keys.CreateNewKey(now, now.AddDays(90));
        keys.RevokeKey(first.KeyId, "replaced");
        keys.RevokeAllKeys(now, "rotated");
    }

    [Fact]
    public async Task The_key_and_revocation_files_DataProtection_writes_are_restored()
    {
        WriteRealKeyRing();
        var written = Directory.EnumerateFiles(SourceKeys).Select(p => Path.GetFileName(p)).ToList();
        written.Should().Contain(n => n.StartsWith("key-")).And.Contain(n => n.StartsWith("revocation-"));
        var archive = new MemoryBackupArchive();
        var ct = TestContext.Current.CancellationToken;

        await new DataProtectionKeysBackupSection(new DataProtectionKeysBackupOptions { Directory = SourceKeys }).WriteAsync(archive, ct);
        var result = await new DataProtectionKeysBackupSection(new DataProtectionKeysBackupOptions { Directory = TargetKeys }).ReadAsync(archive, ct);

        Directory.EnumerateFiles(TargetKeys).Select(p => Path.GetFileName(p)).Should().BeEquivalentTo(written);
        result.RowsImported.Should().Be(written.Count);
        result.Warnings.Should().BeEmpty();
    }

    [Theory]
    [InlineData("../escape.xml")]
    [InlineData(@"..\escape.xml")]
    [InlineData("nested/key-1.xml")]
    [InlineData(@"nested\key-1.xml")]
    [InlineData("/etc/cron.d/vora.xml")]
    [InlineData("key 1.xml")]
    [InlineData("key-1.txt")]
    [InlineData("key-1.xml.exe")]
    [InlineData("key-1.XML")]
    [InlineData(".xml")]
    [InlineData("C:escape.xml")]
    [InlineData("key-1.xml\n")]
    [InlineData("")]
    public async Task A_name_DataProtection_would_not_write_is_skipped_with_a_warning(string name)
    {
        var archive = new MemoryBackupArchive();
        var ct = TestContext.Current.CancellationToken;
        await archive.WriteBytesAsync($"{Key}/{name}", "<key />"u8.ToArray(), ct);
        await archive.WriteBytesAsync($"{Key}/key-ok.xml", "<key />"u8.ToArray(), ct);
        await archive.WriteJsonAsync($"{Key}/index.json", new List<string> { name, "key-ok.xml" }, ct);

        var result = await new DataProtectionKeysBackupSection(new DataProtectionKeysBackupOptions { Directory = TargetKeys }).ReadAsync(archive, ct);

        Directory.EnumerateFileSystemEntries(_root, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(_root, p))
            .Should().BeEquivalentTo("target", Path.Combine("target", "dp-keys"), Path.Combine("target", "dp-keys", "key-ok.xml"));
        result.RowsImported.Should().Be(1);
        result.Warnings.Should().Equal($"Skipped '{name}' because it isn't named like a DataProtection key file, so it wasn't written to the keys folder.");
    }
}

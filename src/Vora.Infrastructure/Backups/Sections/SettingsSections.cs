using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Vora.Application.Backups;
using Vora.Application.Webhooks;
using Vora.Domain.Entities.Integrations;
using Vora.Domain.Entities.Notifications;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Domain.Entities.Webhooks;
using Vora.Infrastructure.Persistence;

namespace Vora.Infrastructure.Backups.Sections;

public sealed class ServerSettingsBackupSection : EntityTableBackupSection<ServerSetting>
{
    public ServerSettingsBackupSection(VoraDbContext db) : base(db) { }
    public override string Key => "settings.server";
    public override string DisplayName => "Server Settings";
    public override BackupSectionGroup Group => BackupSectionGroup.Settings;
    protected override DbSet<ServerSetting> Set(VoraDbContext db) => db.ServerSettings;

    protected override Task<List<ServerSetting>> PrepareRowsAsync(IBackupReader reader, List<ServerSetting> rows, BackupSkipTally tally, CancellationToken ct)
    {
        foreach (var row in rows)
        {
            row.DvrStoragePath = reader.Paths.MapOrNull(row.DvrStoragePath);
            row.TranscoderTempDirectory = reader.Paths.Map(row.TranscoderTempDirectory);
            row.BackupConfigurationJson = BackupFolders.MapBackupsFolder(row.BackupConfigurationJson, reader.Paths);
        }
        return Task.FromResult(rows);
    }
}

public sealed class AuthProvidersBackupSection : EntityTableBackupSection<AuthProvider>
{
    public AuthProvidersBackupSection(VoraDbContext db) : base(db) { }
    public override string Key => "settings.auth-providers";
    public override string DisplayName => "Sign-in Providers";
    public override BackupSectionGroup Group => BackupSectionGroup.Settings;
    public override bool RequiresExplicitConfirm => true;
    public override string? DestructiveWarning =>
        "Replaces the sign-in providers. Providers that are not in the backup are removed along with the links people made to them. The saved client secrets only decrypt with the matching DataProtection keys.";
    protected override DbSet<AuthProvider> Set(VoraDbContext db) => db.AuthProviders;
}

public sealed class WebhookConnectionsBackupSection : EntityTableBackupSection<WebhookConnection>
{
    public WebhookConnectionsBackupSection(VoraDbContext db) : base(db) { }
    public override string Key => "settings.webhook-connections";
    public override string DisplayName => "Library Update Connections";
    public override BackupSectionGroup Group => BackupSectionGroup.Settings;
    public override bool RequiresExplicitConfirm => true;
    public override string? DestructiveWarning =>
        "Replaces the Radarr, Sonarr, Lidarr and custom webhook connections. Connections that are not in the backup are removed. Their secrets only decrypt with the matching DataProtection keys; without them, regenerate each secret and update the app.";
    protected override DbSet<WebhookConnection> Set(VoraDbContext db) => db.WebhookConnections;

    protected override Task<List<WebhookConnection>> PrepareRowsAsync(IBackupReader reader, List<WebhookConnection> rows, BackupSkipTally tally, CancellationToken ct)
    {
        if (reader.Paths.IsEmpty) return Task.FromResult(rows);
        foreach (var row in rows)
        {
            var mappings = MediaWebhookPathMappings.Parse(row.PathMappings);
            if (mappings.All(m => reader.Paths.Map(m.To) == m.To)) continue;
            row.PathMappings = string.Join('\n', mappings.Select(m => $"{m.From} => {reader.Paths.Map(m.To)}"));
        }
        return Task.FromResult(rows);
    }
}

public sealed class PluginSettingsBackupSection : EntityTableBackupSection<PluginSettingValue>
{
    public PluginSettingsBackupSection(VoraDbContext db) : base(db) { }
    public override string Key => "settings.plugins";
    public override string DisplayName => "Plugin Settings";
    public override BackupSectionGroup Group => BackupSectionGroup.Settings;
    protected override DbSet<PluginSettingValue> Set(VoraDbContext db) => db.PluginSettings;
}

public sealed class OutgoingWebhooksBackupSection : EntityTableBackupSection<OutgoingWebhook>
{
    public OutgoingWebhooksBackupSection(VoraDbContext db) : base(db) { }
    public override string Key => BackupManager.OutgoingWebhooksKey;
    public override string DisplayName => "Outgoing Webhooks";
    public override BackupSectionGroup Group => BackupSectionGroup.Settings;
    protected override DbSet<OutgoingWebhook> Set(VoraDbContext db) => db.OutgoingWebhooks;
}

public sealed partial class DataProtectionKeysBackupSection : IBackupSection
{
    private readonly string _keysDirectory;

    public DataProtectionKeysBackupSection(DataProtectionKeysBackupOptions options)
    {
        _keysDirectory = options.Directory;
    }

    public string Key => "settings.data-protection";
    public string DisplayName => "DataProtection Keys";
    public BackupSectionGroup Group => BackupSectionGroup.Security;
    public bool RequiresExplicitConfirm => true;
    public bool CanGrowLarge => false;
    public string? DestructiveWarning =>
        "Contains the keys that decrypt the saved SMTP password. Restoring replaces all keys on this server; existing encrypted values may no longer decrypt unless the matching keys are also imported.";

    public async Task WriteAsync(IBackupWriter writer, CancellationToken ct)
    {
        if (!Directory.Exists(_keysDirectory)) return;
        var files = new List<string>();
        foreach (var file in Directory.EnumerateFiles(_keysDirectory, "*.xml"))
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(file);
            var bytes = await File.ReadAllBytesAsync(file, ct);
            await writer.WriteBytesAsync($"{Key}/{name}", bytes, ct);
            files.Add(name);
        }
        await writer.WriteJsonAsync($"{Key}/index.json", files, ct);
    }

    public async Task<BackupSectionImportResult> ReadAsync(IBackupReader reader, CancellationToken ct)
    {
        var index = await reader.ReadJsonAsync<List<string>>($"{Key}/index.json", ct);
        if (index == null) return new BackupSectionImportResult();
        Directory.CreateDirectory(_keysDirectory);

        var imported = 0;
        var warnings = new List<string>();
        foreach (var name in index)
        {
            ct.ThrowIfCancellationRequested();
            if (!IsKeyFileName(name))
            {
                warnings.Add($"Skipped '{name}' because it isn't named like a DataProtection key file, so it wasn't written to the keys folder.");
                continue;
            }
            var bytes = await reader.ReadBytesAsync($"{Key}/{name}", ct);
            if (bytes == null)
            {
                warnings.Add($"Missing key file '{name}' in backup.");
                continue;
            }
            var target = Path.Combine(_keysDirectory, name);
            await File.WriteAllBytesAsync(target, bytes, ct);
            imported++;
        }

        return new BackupSectionImportResult { RowsImported = imported, Warnings = warnings };
    }

    private static bool IsKeyFileName(string? name) =>
        !string.IsNullOrEmpty(name)
        && name.IndexOfAny(['/', '\\']) < 0
        && Path.GetFileName(name) == name
        && KeyFileName().IsMatch(name);

    [GeneratedRegex(@"\A[A-Za-z0-9_-]+\.xml\z")]
    private static partial Regex KeyFileName();
}

public sealed class DataProtectionKeysBackupOptions
{
    public string Directory { get; set; } = string.Empty;
}

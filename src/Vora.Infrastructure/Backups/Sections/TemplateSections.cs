using Microsoft.EntityFrameworkCore;
using Vora.Application.Backups;
using Vora.Application.Templates;
using Vora.Application.Themes;
using Vora.Domain.Entities.Email;
using Vora.Domain.Entities.Posters;
using Vora.Domain.Entities.Templates;
using Vora.Infrastructure.Persistence;

namespace Vora.Infrastructure.Backups.Sections;

/// <summary>The custom templates an admin made: their files and who each is shared with. A restore adds or replaces, and never removes one.</summary>
public sealed class ClientTemplatesBackupSection(IClientTemplateEditor editor, ITemplateSharingStore sharing) : IBackupSection
{
    private const string ListFile = "templates.json";

    public string Key => "templates.client-templates";
    public string DisplayName => "Client Templates";
    public BackupSectionGroup Group => BackupSectionGroup.Templates;
    public bool RequiresExplicitConfirm => false;
    public bool CanGrowLarge => false;
    public string? DestructiveWarning => null;

    public async Task WriteAsync(IBackupWriter writer, CancellationToken ct)
    {
        var templates = editor.ReadOwnTemplates();
        var list = templates
            .Select(template => new SavedTemplate(template.Key, template.Value.Keys.ToList(), sharing.Get(template.Key)))
            .ToList();
        await writer.WriteJsonAsync($"{Key}/{ListFile}", list, ct);

        await BundleBackup.WriteFilesAsync(writer, Key, templates, ct);
    }

    public async Task<BackupSectionImportResult> ReadAsync(IBackupReader reader, CancellationToken ct)
    {
        var list = await reader.ReadJsonAsync<List<SavedTemplate>>($"{Key}/{ListFile}", ct);
        if (list == null) return new BackupSectionImportResult();

        var templates = await BundleBackup.ReadFilesAsync(reader, Key, list.Select(saved => (saved.Id, saved.Files)), ct);
        await editor.RestoreAsync(templates, list.DistinctBy(saved => saved.Id).ToDictionary(saved => saved.Id, saved => saved.Sharing));
        return new BackupSkipTally().ToResult(templates.Count);
    }

    private sealed record SavedTemplate(string Id, List<string> Files, TemplateSharing Sharing);
}

/// <summary>The admin themes an admin made. A restore adds or replaces, and never removes one.</summary>
public sealed class AdminThemesBackupSection(IThemeEditor editor) : IBackupSection
{
    private const string ListFile = "themes.json";

    public string Key => "templates.admin-themes";
    public string DisplayName => "Admin Themes";
    public BackupSectionGroup Group => BackupSectionGroup.Templates;
    public bool RequiresExplicitConfirm => false;
    public bool CanGrowLarge => false;
    public string? DestructiveWarning => null;

    public async Task WriteAsync(IBackupWriter writer, CancellationToken ct)
    {
        var themes = editor.ReadOwnThemes();
        await writer.WriteJsonAsync($"{Key}/{ListFile}", themes.Select(theme => new SavedTheme(theme.Key, theme.Value.Keys.ToList())).ToList(), ct);
        await BundleBackup.WriteFilesAsync(writer, Key, themes, ct);
    }

    public async Task<BackupSectionImportResult> ReadAsync(IBackupReader reader, CancellationToken ct)
    {
        var list = await reader.ReadJsonAsync<List<SavedTheme>>($"{Key}/{ListFile}", ct);
        if (list == null) return new BackupSectionImportResult();

        var themes = await BundleBackup.ReadFilesAsync(reader, Key, list.Select(saved => (saved.Id, saved.Files)), ct);
        await editor.RestoreAsync(themes);
        return new BackupSkipTally().ToResult(themes.Count);
    }

    private sealed record SavedTheme(string Id, List<string> Files);
}

internal static class BundleBackup
{
    public static async Task WriteFilesAsync(
        IBackupWriter writer, string key, IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>> bundles, CancellationToken ct)
    {
        foreach (var (id, files) in bundles)
        {
            foreach (var (name, content) in files) await writer.WriteBytesAsync($"{key}/{id}/{name}", content, ct);
        }
    }

    public static async Task<Dictionary<string, IReadOnlyDictionary<string, byte[]>>> ReadFilesAsync(
        IBackupReader reader, string key, IEnumerable<(string Id, List<string> Files)> saved, CancellationToken ct)
    {
        var bundles = new Dictionary<string, IReadOnlyDictionary<string, byte[]>>(StringComparer.Ordinal);
        foreach (var (id, names) in saved)
        {
            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var name in names)
            {
                if (await reader.ReadBytesAsync($"{key}/{id}/{name}", ct) is { } content) files[name] = content;
            }

            bundles[id] = files;
        }

        return bundles;
    }
}

public sealed class ClientTemplateSchedulesBackupSection : EntityTableBackupSection<ClientTemplateSchedule>
{
    public ClientTemplateSchedulesBackupSection(VoraDbContext db) : base(db) { }
    public override string Key => "templates.client-schedules";
    public override string DisplayName => "Client Template Schedules";
    public override BackupSectionGroup Group => BackupSectionGroup.Templates;
    protected override DbSet<ClientTemplateSchedule> Set(VoraDbContext db) => db.ClientTemplateSchedules;
}

public sealed class EmailTemplatesBackupSection : EntityTableBackupSection<EmailTemplate>
{
    public EmailTemplatesBackupSection(VoraDbContext db) : base(db) { }
    public override string Key => "templates.email";
    public override string DisplayName => "Email Templates";
    public override BackupSectionGroup Group => BackupSectionGroup.Templates;
    protected override DbSet<EmailTemplate> Set(VoraDbContext db) => db.EmailTemplates;
}

public sealed class OverlayTemplatesBackupSection : EntityTableBackupSection<OverlayTemplate>
{
    public OverlayTemplatesBackupSection(VoraDbContext db) : base(db) { }
    public override string Key => "templates.overlay";
    public override string DisplayName => "Overlay Templates";
    public override BackupSectionGroup Group => BackupSectionGroup.Templates;
    protected override DbSet<OverlayTemplate> Set(VoraDbContext db) => db.OverlayTemplates;
}

using Microsoft.EntityFrameworkCore;
using Vora.Application.Backups;
using Vora.Application.Templates;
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

        foreach (var (id, files) in templates)
        {
            foreach (var (name, content) in files) await writer.WriteBytesAsync(PathOf(id, name), content, ct);
        }
    }

    public async Task<BackupSectionImportResult> ReadAsync(IBackupReader reader, CancellationToken ct)
    {
        var list = await reader.ReadJsonAsync<List<SavedTemplate>>($"{Key}/{ListFile}", ct);
        if (list == null) return new BackupSectionImportResult();

        var templates = new Dictionary<string, IReadOnlyDictionary<string, byte[]>>(StringComparer.Ordinal);
        foreach (var saved in list)
        {
            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var name in saved.Files)
            {
                if (await reader.ReadBytesAsync(PathOf(saved.Id, name), ct) is { } content) files[name] = content;
            }

            templates[saved.Id] = files;
        }

        await editor.RestoreAsync(templates, list.DistinctBy(saved => saved.Id).ToDictionary(saved => saved.Id, saved => saved.Sharing));
        return new BackupSkipTally().ToResult(templates.Count);
    }

    private string PathOf(string id, string name) => $"{Key}/{id}/{name}";

    private sealed record SavedTemplate(string Id, List<string> Files, TemplateSharing Sharing);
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

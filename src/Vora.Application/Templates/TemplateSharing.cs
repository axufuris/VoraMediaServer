using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Vora.Application.Templates;

/// <summary>Who may use a template. An account covers every profile on it.</summary>
public sealed record TemplateSharing
{
    public static readonly TemplateSharing WithEveryone = new() { Everyone = true };
    public static readonly TemplateSharing WithNobody = new();

    public bool Everyone { get; init; }
    public List<Guid> AccountIds { get; init; } = [];
    public List<Guid> ProfileIds { get; init; } = [];

    public bool Covers(Guid accountId, Guid profileId) =>
        Everyone || AccountIds.Contains(accountId) || ProfileIds.Contains(profileId);
}

public interface ITemplateSharingStore
{
    TemplateSharing Get(string templateId);
    bool Has(string templateId);
    void Set(string templateId, TemplateSharing sharing);
    void Remove(string templateId);
}

/// <summary>
/// Keeps the choices in <c>sharing.json</c> beside the templates, so they stay with the files they belong to.
/// A template with no entry was put there by hand and is for everyone.
/// </summary>
public class TemplateSharingStore : ITemplateSharingStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string _file;
    private readonly ILogger<TemplateSharingStore> _logger;
    private readonly Lock _lock = new();
    private readonly bool _unreadable;
    private Dictionary<string, TemplateSharing> _entries = new(StringComparer.Ordinal);

    public TemplateSharingStore(string templatesFolder, ILogger<TemplateSharingStore> logger)
    {
        _file = Path.Combine(templatesFolder, "sharing.json");
        _logger = logger;
        try
        {
            if (File.Exists(_file))
            {
                var saved = JsonSerializer.Deserialize<Dictionary<string, TemplateSharing>>(File.ReadAllText(_file), Json);
                if (saved != null) _entries = new(saved.Where(entry => entry.Value != null), StringComparer.Ordinal);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _unreadable = true;
            _logger.LogError(ex, "Could not read {File}. Only admins can use the custom templates until each one is shared again", _file);
        }
    }

    public TemplateSharing Get(string templateId)
    {
        lock (_lock)
        {
            return _entries.GetValueOrDefault(templateId) ?? (_unreadable ? TemplateSharing.WithNobody : TemplateSharing.WithEveryone);
        }
    }

    public bool Has(string templateId)
    {
        lock (_lock) return _entries.ContainsKey(templateId);
    }

    public void Set(string templateId, TemplateSharing sharing) => Save(entries => entries[templateId] = sharing);

    public void Remove(string templateId) => Save(entries => entries.Remove(templateId));

    private void Save(Action<Dictionary<string, TemplateSharing>> change)
    {
        lock (_lock)
        {
            var entries = new Dictionary<string, TemplateSharing>(_entries, StringComparer.Ordinal);
            change(entries);
            TemplateFiles.WriteWhole(_file, JsonSerializer.SerializeToUtf8Bytes(entries, Json));
            _entries = entries;
        }
    }
}

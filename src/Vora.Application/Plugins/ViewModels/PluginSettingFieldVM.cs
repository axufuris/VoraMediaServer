namespace Vora.Application.Plugins.ViewModels;

public class PluginSettingFieldVM
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Placeholder { get; set; } = string.Empty;
    public bool Required { get; set; }
    public List<string> Options { get; set; } = new();

    // For a time of day: the zone it was set in.
    public string? TimeZone { get; set; }
}
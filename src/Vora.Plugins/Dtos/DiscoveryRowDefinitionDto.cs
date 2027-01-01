namespace Vora.Plugins.Dtos;

public class DiscoveryRowDefinitionDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ProviderId { get; set; } = string.Empty;
    public string Section { get; set; } = DiscoverySections.Screen;
    public bool IsOnByDefault { get; set; }
}

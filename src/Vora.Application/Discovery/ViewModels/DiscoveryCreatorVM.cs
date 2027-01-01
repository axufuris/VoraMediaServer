using Vora.Plugins.Dtos;

namespace Vora.Application.Discovery.ViewModels;

public class DiscoveryCreatorVM
{
    public string Name { get; set; } = string.Empty;
    public string? ExternalId { get; set; }

    public static List<DiscoveryCreatorVM> ListFrom(IEnumerable<DiscoveryCreatorDto> creators) =>
        creators.Select(creator => new DiscoveryCreatorVM { Name = creator.Name, ExternalId = creator.ExternalId }).ToList();
}

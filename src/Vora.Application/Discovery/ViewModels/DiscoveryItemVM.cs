using Vora.Domain.Enums;
using Vora.Plugins.Dtos;

namespace Vora.Application.Discovery.ViewModels;

public class DiscoveryItemVM
{
    public string ExternalId { get; set; } = string.Empty;
    public string ProviderId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Type { get; set; } = "Movie";
    public int? Year { get; set; }
    public DateOnly? ReleaseDate { get; set; }
    public string? PosterUrl { get; set; }
    public string? ContentRating { get; set; }
    public bool InLibrary { get; set; }

    // The local item this title resolves to, when it is in the library. Lets a
    // client open the copy on the server instead of the provider page.
    public Guid? MediaItemId { get; set; }
    public RequestStatus? RequestStatus { get; set; }
    public List<DiscoveryCreatorVM> Authors { get; set; } = new();
    public Guid? OtherEditionId { get; set; }

    public static DiscoveryItemVM From(DiscoveryItemDto item, LocalCopy local) => new()
    {
        ExternalId = item.ExternalId,
        ProviderId = item.ProviderId,
        Title = item.Title,
        Type = item.Type,
        Year = item.Year,
        ReleaseDate = item.ReleaseDate,
        PosterUrl = item.PosterUrl,
        ContentRating = item.ContentRating,
        Authors = DiscoveryCreatorVM.ListFrom(item.Authors),
        InLibrary = local.MediaItemId != null,
        MediaItemId = local.MediaItemId,
        OtherEditionId = local.OtherEditionId,
        RequestStatus = local.RequestStatus
    };
}

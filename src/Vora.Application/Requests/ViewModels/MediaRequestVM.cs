using System.Linq.Expressions;
using System.Text.Json.Serialization;
using Vora.Domain.Entities.Requests;

namespace Vora.Application.Requests.ViewModels;

public class MediaRequestVM
{
    public Guid Id { get; set; }
    public string ExternalId { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? PosterUrl { get; set; }
    public string? Author => ReadingRequestDetails.Read(DetailsJson).Author;
    public bool BothFormats => ReadingRequestDetails.Read(DetailsJson).BothFormats;

    [JsonIgnore]
    public string? DetailsJson { get; set; }

    public string ProviderId { get; set; } = string.Empty;
    public int Status { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool AutoApproved { get; set; }
    public List<string> ApprovalReasons { get; set; } = new();
    public List<string> ApprovalMessages { get; set; } = new();
    public int? MissingEpisodes { get; set; }
    public int? MissingSeasons { get; set; }
    public string? AssignedServerName { get; set; }
    public IEnumerable<MediaRequestUserVM> Requesters { get; set; } = new List<MediaRequestUserVM>();

    public static Expression<Func<MediaRequest, MediaRequestVM>> Projection =>
        r => new MediaRequestVM
        {
            Id = r.Id,
            ExternalId = r.ExternalId,
            Type = r.Type,
            Title = r.Title,
            PosterUrl = r.PosterUrl,
            DetailsJson = r.DetailsJson,
            Status = (int)r.Status,
            ProviderId = r.ProviderId,
            CreatedAt = r.CreatedAt,
            AutoApproved = r.AutoApproved,
            ApprovalReasons = r.ApprovalReasons,
            ApprovalMessages = r.ApprovalNotes,
            MissingEpisodes = r.MissingEpisodes,
            MissingSeasons = r.MissingSeasons,
            AssignedServerName = r.AssignedServer != null ? r.AssignedServer.Name : null,
            Requesters = r.Requesters.Select(req => new MediaRequestUserVM
            {
                ProfileId = req.ProfileId,
                RequestedAt = req.RequestedAt,
                Profile = new UserProfileSimpleVM
                {
                    Name = req.Profile.Name,
                    ProfileImageUrl = req.Profile.ProfileImageUrl
                }
            })
        };
}

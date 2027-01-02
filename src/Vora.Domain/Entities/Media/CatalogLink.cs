using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Comics;

namespace Vora.Domain.Entities.Media;

public class CatalogLink
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid? MediaItemId { get; set; }
    public virtual MediaItem? MediaItem { get; set; }

    public Guid? ComicRunId { get; set; }
    public virtual ComicRun? ComicRun { get; set; }

    public Guid? ActorId { get; set; }
    public virtual Actor? Actor { get; set; }

    public Guid? ComicTopicId { get; set; }
    public virtual ComicTopic? ComicTopic { get; set; }

    public required string ProviderId { get; set; }
    public string? ExternalId { get; set; }
    public string? Region { get; set; }
    public string? PageUrl { get; set; }
    public List<string> TextSources { get; set; } = [];
    public List<string> Authors { get; set; } = [];
    public List<string> Supplied { get; set; } = [];
    public DateTime CheckedAt { get; set; }
}

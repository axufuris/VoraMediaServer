using Vora.Domain.Enums;

namespace Vora.Domain.Entities.Comics;

public class ComicTopic
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public ComicTopicKind Kind { get; set; }
    public required string Name { get; set; }
    public required string MatchKey { get; set; }
    public string? ImageUrl { get; set; }

    public virtual ICollection<ComicIssueTopic> Issues { get; set; } = new List<ComicIssueTopic>();
}

public class ComicIssueTopic
{
    public Guid ComicIssueId { get; set; }
    public virtual ComicIssue ComicIssue { get; set; } = null!;

    public Guid ComicTopicId { get; set; }
    public virtual ComicTopic ComicTopic { get; set; } = null!;

    public decimal? Position { get; set; }
}

using Vora.Application.Artwork;
using Vora.Domain.Enums;

namespace Vora.Application.Requests.ViewModels;

public sealed class ReadingRequestTypeVM
{
    public required string Type { get; init; }
    public bool LetsPersonChoose { get; init; }
    public bool StartsOnBoth { get; init; }
}

public sealed class RequestableTitleVM
{
    public required string ExternalId { get; init; }
    public required string Title { get; init; }
    public string? Author { get; init; }
    public int? Year { get; init; }
    public string? Publisher { get; init; }
    public string? Description { get; init; }
    public int? IssueCount { get; init; }
    public string? IssueNumber { get; init; }
    public DateOnly? ReleaseDate { get; init; }
    public bool HasBothFormats { get; init; }

    [RemoteImage]
    public string? CoverUrl { get; init; }

    public Guid? MediaItemId { get; init; }
    public RequestStatus? RequestStatus { get; set; }
}

public sealed class RequestableMatchVM
{
    public RequestableTitleVM? Title { get; init; }
    public string? Message { get; init; }
}

public sealed class RequestableTitlesVM
{
    public IReadOnlyList<RequestableTitleVM> Titles { get; init; } = [];
    public string? Message { get; init; }
}

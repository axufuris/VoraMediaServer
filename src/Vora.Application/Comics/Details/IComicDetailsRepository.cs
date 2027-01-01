using Vora.Application.Books.Details;
using Vora.Plugins.Dtos;

namespace Vora.Application.Comics.Details;

public static class ComicDetail
{
    public const string StoryTitle = "StoryTitle";
    public const string Overview = "Overview";
    public const string Publisher = "Publisher";
    public const string ReleaseDate = "ReleaseDate";
    public const string AgeRating = "AgeRating";
    public const string People = "People";
    public const string Topics = "Topics";
}

public sealed record ComicRunToLookUp
{
    public required Guid Id { get; init; }
    public required Guid LibraryId { get; init; }
    public required Guid SeriesId { get; init; }
    public required string SeriesTitle { get; init; }
    public int? StartYear { get; init; }
    public int? VolumeNumber { get; init; }
    public string? Publisher { get; init; }
    public string? ComicVineId { get; init; }
    public bool IsCollectedEdition { get; init; }
    public IReadOnlyList<KnownCatalogLink> Links { get; init; } = [];
    public IReadOnlyList<ComicIssueToLookUp> Issues { get; init; } = [];
}

public sealed record ComicIssueToLookUp(Guid Id, string Number, string? ComicVineId, IReadOnlyList<KnownCatalogLink> Links);

public interface IComicDetailsRepository
{
    Task<List<Guid>> GetDueRunsAsync(Guid libraryId, IReadOnlyCollection<string> providerIds, DateTime askAgainBefore, DateTime refreshedBefore, CancellationToken cancellationToken = default);
    Task<ComicRunToLookUp?> GetRunAsync(Guid runId, CancellationToken cancellationToken = default);
    Task SaveSeriesAsync(Guid runId, string providerId, ComicSeriesMetadata? found, bool isChosen, CancellationToken cancellationToken = default);
    Task SaveIssueAsync(Guid issueId, string providerId, ComicIssueMetadata? found, CancellationToken cancellationToken = default);
    Task<Guid?> AskAgainAsync(Guid seriesId, CancellationToken cancellationToken = default);
}

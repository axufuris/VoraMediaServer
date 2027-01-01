using Vora.Application.Libraries.ViewModels;
using Vora.Application.Media.ViewModels;
using Vora.Domain.Enums;

namespace Vora.Application.Media.Related;

public interface IRelatedTitlesRepository
{
    Task<RelatedSubject?> FindSubjectAsync(Guid mediaItemId);
    Task<List<RelatedCollection>> GetCollectionsAsync(RelatedSubject subject, MediaAccessFilter access, DateOnly today, int count);
    Task<List<RelatedMember>> GetMembersAsync(IReadOnlyCollection<Guid> collectionIds, MediaAccessFilter access);
    Task<List<RelatedTitle>> GetSimilarAsync(RelatedSubject subject, IReadOnlyCollection<Guid> shown, MediaAccessFilter access, int count);
    Task<List<LibraryItemVM>> GetTitlesAsync(IReadOnlyCollection<Guid> ids, Guid? profileId);
    Task<List<UpNextItemVM>> GetUpNextItemsAsync(IReadOnlyCollection<Guid> ids);
}

public enum RelatedSubjectType
{
    Movie,
    Show,
    Season,
    Episode
}

public sealed record RelatedSubject(Guid ItemId, Guid TitleId, string? TmdbId, LibraryType LibraryType, RelatedSubjectType Type, string Title = "", DateOnly? ReleaseDate = null)
{
    public bool IsMovie => Type == RelatedSubjectType.Movie;
}

public sealed record RelatedCollection(Guid Id, string Title, CollectionSortOrder Sort);

public sealed record RelatedTitle(Guid Id, string? TmdbId, string Title = "", DateOnly? ReleaseDate = null)
{
    public bool IsAnotherCopyOf(RelatedTitle other) =>
        Id == other.Id
        || TmdbId != null && TmdbId == other.TmdbId
        || (TmdbId == null || other.TmdbId == null) && Title.Length > 0 && ReleaseDate?.Year == other.ReleaseDate?.Year && string.Equals(Title.Trim(), other.Title.Trim(), StringComparison.OrdinalIgnoreCase);
}

public sealed record RelatedMember(
    Guid CollectionId,
    Guid Id,
    string? TmdbId,
    bool IsMovie,
    string SortTitle,
    DateOnly? ReleaseDate,
    DateTime AddedAt,
    decimal SortOrder,
    string Title = "");

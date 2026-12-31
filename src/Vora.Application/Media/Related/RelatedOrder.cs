using Vora.Domain.Enums;

namespace Vora.Application.Media.Related;

public static class RelatedOrder
{
    public static List<RelatedMember> AsListed(IEnumerable<RelatedMember> members, CollectionSortOrder sort) => sort switch
    {
        CollectionSortOrder.Chronological => members
            .OrderBy(m => m.SortOrder > 0 ? m.SortOrder : decimal.MaxValue)
            .ThenBy(m => m.ReleaseDate ?? DateOnly.MaxValue)
            .ThenBy(m => m.Id)
            .ToList(),
        CollectionSortOrder.ReleaseDateDesc => members.OrderByDescending(m => m.ReleaseDate ?? DateOnly.MinValue).ThenBy(m => m.Id).ToList(),
        CollectionSortOrder.DateAddedDesc => members.OrderByDescending(m => m.AddedAt).ThenBy(m => m.Id).ToList(),
        CollectionSortOrder.Alphabetical => members.OrderBy(m => m.SortTitle, StringComparer.OrdinalIgnoreCase).ThenBy(m => m.Id).ToList(),
        _ => members.OrderBy(m => m.ReleaseDate ?? DateOnly.MaxValue).ThenBy(m => m.Id).ToList()
    };

    public static List<RelatedMember> AsWatched(IEnumerable<RelatedMember> members, CollectionSortOrder sort) =>
        AsListed(members, sort == CollectionSortOrder.Chronological ? sort : CollectionSortOrder.ReleaseDateAsc);

    public static List<RelatedMember> StartingAfter(List<RelatedMember> ordered, RelatedSubject subject)
    {
        var position = ordered.FindIndex(m => m.Id == subject.TitleId);
        return position < 0 ? ordered : ordered.Skip(position + 1).Concat(ordered.Take(position)).ToList();
    }
}

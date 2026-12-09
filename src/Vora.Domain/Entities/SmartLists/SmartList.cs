using Vora.Domain.Entities.Library;
using Vora.Domain.Enums;

namespace Vora.Domain.Entities.SmartLists;

public class SmartList
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;

    public SmartListSource Source { get; set; } = SmartListSource.Library;
    public string? DefaultKey { get; set; }

    public string FilterRulesJson { get; set; } = "{}";

    public SmartListSortBy SortBy { get; set; } = SmartListSortBy.DateAddedDesc;
    public int MaxItems { get; set; } = 20;
    public int DisplayOrder { get; set; }

    public bool ShowOnHomepage { get; set; } = true;
    public bool ShowToFriends { get; set; } = true;

    public int? ActiveStartMonth { get; set; }
    public int? ActiveStartDay { get; set; }
    public int? ActiveEndMonth { get; set; }
    public int? ActiveEndDay { get; set; }

    public List<Guid> LibraryIds { get; set; } = [];

    public Guid? CollectionId { get; set; }
    public virtual Collection? Collection { get; set; }
}

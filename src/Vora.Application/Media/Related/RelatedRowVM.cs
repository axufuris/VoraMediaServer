using Vora.Application.Libraries.ViewModels;

namespace Vora.Application.Media.Related;

public enum RelatedRowKind
{
    Collection,
    Similar
}

public class RelatedRowVM
{
    public RelatedRowKind Kind { get; set; }
    public string Title { get; set; } = string.Empty;
    public Guid? CollectionId { get; set; }
    public bool HasMore { get; set; }
    public List<LibraryItemVM> Items { get; set; } = new();
}

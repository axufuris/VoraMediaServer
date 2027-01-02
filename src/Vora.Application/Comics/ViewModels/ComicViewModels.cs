using Vora.Application.Artwork;
using Vora.Application.Books.ViewModels;
using Vora.Application.Comics.Text;
using Vora.Domain.Enums;

namespace Vora.Application.Comics.ViewModels;

public class ComicSeriesListItemVM
{
    public Guid Id { get; set; }
    public Guid LibraryId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? CoverUrl { get; set; }
    public int? StartYear { get; set; }
    public string? Publisher { get; set; }
    public int Issues { get; set; }
    public int CollectedEditions { get; set; }
    public int Unread { get; set; }
    public DateTime AddedAt { get; set; }
    public DateTime? LastReadAt { get; set; }
}

public class ComicSeriesPageVM
{
    public int Total { get; set; }
    public List<ComicSeriesListItemVM> Items { get; set; } = [];
}

public class ComicSeriesDetailsVM : ComicSeriesListItemVM
{
    public string? Overview { get; set; }
    public string? AgeRating { get; set; }
    public decimal? MyRating { get; set; }
    public decimal? ServerAdminRating { get; set; }
    public ComicDirection Direction { get; set; }
    public List<ComicRunVM> Runs { get; set; } = [];
    public List<ComicPersonVM> People { get; set; } = [];
    public List<ComicTopicVM> Topics { get; set; } = [];
    public ComicUpNextVM? UpNext { get; set; }
    public List<CatalogCreditVM> Credits { get; set; } = [];
}

public class ComicRunVM
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public int? VolumeNumber { get; set; }
    public int? StartYear { get; set; }
    public string? Publisher { get; set; }
    public int Issues { get; set; }
    public int Unread { get; set; }
}

public enum ComicUpNextKind
{
    Start,
    Continue,
    Next,
    ReadAgain
}

public class ComicUpNextVM
{
    public ComicUpNextKind Kind { get; set; }
    public ComicIssueListItemVM Issue { get; set; } = new();
}

public class ComicIssueListItemVM
{
    public Guid Id { get; set; }
    public Guid LibraryId { get; set; }
    public Guid SeriesId { get; set; }
    public string SeriesTitle { get; set; } = string.Empty;
    public Guid RunId { get; set; }
    public ComicIssueKind Kind { get; set; }
    public bool IsCollected { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Number { get; set; }
    public string? NumberEnd { get; set; }
    public int? VolumeNumber { get; set; }
    public int? VolumeNumberEnd { get; set; }
    public string? StoryTitle { get; set; }
    public string? CoverUrl { get; set; }
    public DateOnly? ReleaseDate { get; set; }
    public int ReadingOrder { get; set; }
    public int PageCount { get; set; }
    public int PageIndex { get; set; }
    public double Progress { get; set; }
    public bool IsFinished { get; set; }
    public DateTime AddedAt { get; set; }
    public bool HidesSpoilers { get; set; }
}

public class ComicIssuePageVM
{
    public int Total { get; set; }
    public List<ComicIssueListItemVM> Items { get; set; } = [];
}

public class ComicIssueDetailsVM : ComicIssueListItemVM
{
    public string? Overview { get; set; }
    public string? Publisher { get; set; }
    public string? AgeRating { get; set; }
    public decimal? MyRating { get; set; }
    public decimal? ServerAdminRating { get; set; }
    public ComicDirection Direction { get; set; }
    public List<ComicPersonVM> People { get; set; } = [];
    public List<ComicTopicVM> Topics { get; set; } = [];
    public List<ComicVersionVM> Versions { get; set; } = [];
    public ComicIssueListItemVM? Previous { get; set; }
    public ComicIssueListItemVM? Next { get; set; }
    public ComicReadingStateVM State { get; set; } = new();
    public List<CatalogCreditVM> Credits { get; set; } = [];
}

public class ComicVersionVM
{
    public Guid Id { get; set; }
    public string? Format { get; set; }
    public long SizeBytes { get; set; }
}

public class ComicPersonVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public List<string> Roles { get; set; } = [];
    public int Issues { get; set; }
    public int Series { get; set; }
}

public class ComicPictureCreditsVM
{
    public List<CatalogCreditVM> StoryArcs { get; set; } = [];
    public List<CatalogCreditVM> Characters { get; set; } = [];
    public List<CatalogCreditVM> Teams { get; set; } = [];
    public List<CatalogCreditVM> Creators { get; set; } = [];
}

public class ComicTopicVM
{
    public Guid Id { get; set; }
    public ComicTopicKind Kind { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public int Issues { get; set; }
    public int Series { get; set; }
}

public class ComicPublisherVM
{
    public string Name { get; set; } = string.Empty;
    public string? CoverUrl { get; set; }
    public int Series { get; set; }
}

public class ComicReadingStateVM
{
    public Guid IssueId { get; set; }
    public int PageIndex { get; set; }
    public double Progress { get; set; }
    public bool IsFinished { get; set; }
    public int TimesFinished { get; set; }
    public string? DeviceName { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public DateTime? LastReadAt { get; set; }
}

public class ContinueReadingComicVM
{
    public ComicUpNextKind Kind { get; set; }
    public ComicIssueListItemVM Issue { get; set; } = new();
    public DateTime LastReadAt { get; set; }
}

public class ComicHistoryVM
{
    public Guid Id { get; set; }
    public Guid IssueId { get; set; }
    public Guid SeriesId { get; set; }
    public string SeriesTitle { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? CoverUrl { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime LastReadAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public double Progress { get; set; }
    public string? DeviceName { get; set; }
}

public class ComicHistoryPageVM
{
    public int Total { get; set; }
    public bool CanRemove { get; set; }
    public List<ComicHistoryVM> Items { get; set; } = [];
}

public class ComicPagesVM
{
    public Guid IssueId { get; set; }
    public Guid VersionId { get; set; }
    public ComicDirection Direction { get; set; }
    public int StartPage { get; set; }
    public DateTime ExpiresAt { get; set; }
    public List<ComicPageVM> Pages { get; set; } = [];
}

public class ComicPageVM
{
    public int Index { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool IsDoublePage { get; set; }
    public string SmallUrl { get; set; } = string.Empty;
    public string MediumUrl { get; set; } = string.Empty;
    public string LargeUrl { get; set; } = string.Empty;
    public List<string> PieceUrls { get; set; } = [];
    public bool IsCredits { get; set; }
    public string? PanelsUrl { get; set; }
    public string? TextUrl { get; set; }
    public bool IsEdited { get; set; }
}

public class ComicPanelsVM
{
    public List<ComicPanelVM> Panels { get; set; } = [];
    public bool IsEdited { get; set; }
}

public class ComicTextsVM
{
    public List<ComicTextRegionVM> Regions { get; set; } = [];
}

public class ComicTextRegionVM : ComicPanelVM
{
    public ComicTextKind Kind { get; set; }
    public string Text { get; set; } = string.Empty;
    public int? Panel { get; set; }
}

public class ComicPanelVM
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
}

public class ComicMatchesVM
{
    public string Name { get; set; } = string.Empty;
    public int? Year { get; set; }
    public List<ComicMatchVM> Matches { get; set; } = [];
    public List<string> Unavailable { get; set; } = [];
}

public class ComicMatchVM
{
    public string ProviderId { get; set; } = string.Empty;
    public string ProviderName { get; set; } = string.Empty;
    public string ExternalId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int? StartYear { get; set; }
    public string? Publisher { get; set; }
    public string? SeriesType { get; set; }
    public int? Issues { get; set; }

    [RemoteImage]
    public string? CoverUrl { get; set; }
}

public class MisnamedComicFileVM
{
    public Guid IssueId { get; set; }
    public Guid SeriesId { get; set; }
    public string FilePath { get; set; } = string.Empty;
    public string FiledAs { get; set; } = string.Empty;
    public int? VolumeNumber { get; set; }
    public int? VolumeYear { get; set; }
    public bool SharesItsNumber { get; set; }
}

using Vora.Domain.Enums;

namespace Vora.Application.Books.ViewModels;

public class BookListItemVM
{
    public Guid Id { get; set; }
    public Guid LibraryId { get; set; }
    public BookFormat Format { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Subtitle { get; set; }
    public string? CoverUrl { get; set; }
    public string? Authors { get; set; }
    public string? Narrators { get; set; }
    public Guid? SeriesId { get; set; }
    public string? SeriesName { get; set; }
    public decimal? SeriesPosition { get; set; }
    public int? Year { get; set; }
    public double LengthSeconds { get; set; }
    public int Editions { get; set; }
    public double PositionSeconds { get; set; }
    public double Progress { get; set; }
    public bool IsFinished { get; set; }
    public DateTime AddedAt { get; set; }
    public bool HidesSpoilers { get; set; }
}

public class BookPageVM
{
    public int Total { get; set; }
    public List<BookListItemVM> Items { get; set; } = [];
}

public class BookDetailsVM : BookListItemVM
{
    public string? Overview { get; set; }
    public string? Publisher { get; set; }
    public string? Language { get; set; }
    public string? Isbn { get; set; }
    public string? Asin { get; set; }
    public string? AgeRating { get; set; }
    public decimal? MyRating { get; set; }
    public decimal? ServerAdminRating { get; set; }
    public List<string> Genres { get; set; } = [];
    public decimal? Rating { get; set; }
    public string? RatingSource { get; set; }
    public List<CatalogCreditVM> Credits { get; set; } = [];
    public bool IsAbridged { get; set; }
    public bool IsProtected { get; set; }
    public List<string> FileFormats { get; set; } = [];
    public bool OpensAsPages { get; set; }
    public List<BookPersonVM> People { get; set; } = [];
    public List<BookChapterVM> Chapters { get; set; } = [];
    public List<BookEditionVM> OtherEditions { get; set; } = [];
    public ReadingStateVM State { get; set; } = new();
}

public class BookPersonVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public bool IsAuthor { get; set; }
    public bool IsNarrator { get; set; }
    public int Books { get; set; }
}

public class BookChapterVM
{
    public int Index { get; set; }
    public string Title { get; set; } = string.Empty;
    public double StartSeconds { get; set; }
    public double EndSeconds { get; set; }
}

public class BookEditionVM
{
    public Guid Id { get; set; }
    public BookFormat Format { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Narrators { get; set; }
    public string? CoverUrl { get; set; }
    public double LengthSeconds { get; set; }
    public bool IsAbridged { get; set; }
    public double Progress { get; set; }
    public DateTime? LastListenedAt { get; set; }
    public BookReadAlongVM? ReadAlong { get; set; }
}

public class BookSeriesVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? CoverUrl { get; set; }
    public string? Authors { get; set; }
    public int Books { get; set; }
}

public class ReadingStateVM
{
    public Guid BookId { get; set; }
    public string? Locator { get; set; }
    public string? DeviceName { get; set; }
    public double PositionSeconds { get; set; }
    public double Progress { get; set; }
    public bool IsFinished { get; set; }
    public int TimesFinished { get; set; }
    public double? PlaybackSpeed { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public DateTime? LastListenedAt { get; set; }
}

public class BookmarkVM
{
    public Guid Id { get; set; }
    public double PositionSeconds { get; set; }
    public string? Note { get; set; }
    public string? ChapterTitle { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class ReadingHistoryVM
{
    public Guid Id { get; set; }
    public Guid BookId { get; set; }
    public BookFormat Format { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Authors { get; set; }
    public string? CoverUrl { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime LastListenedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public double Progress { get; set; }
    public string? DeviceName { get; set; }
}

public class ReadingHistoryPageVM
{
    public int Total { get; set; }
    public bool CanRemove { get; set; }
    public List<ReadingHistoryVM> Items { get; set; } = [];
}

public class ContinueListeningBookVM
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? CoverUrl { get; set; }
    public string? Authors { get; set; }
    public string? Narrators { get; set; }
    public string? ChapterTitle { get; set; }
    public double PositionSeconds { get; set; }
    public double LengthSeconds { get; set; }
    public double SecondsLeft { get; set; }
    public double Progress { get; set; }
    public DateTime LastListenedAt { get; set; }
}

public class ContinueReadingBookVM
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? CoverUrl { get; set; }
    public string? Authors { get; set; }
    public string? SeriesName { get; set; }
    public decimal? SeriesPosition { get; set; }
    public double Progress { get; set; }
    public DateTime LastReadAt { get; set; }
}

public class BookAnnotationVM
{
    public Guid Id { get; set; }
    public AnnotationKind Kind { get; set; }
    public string? Locator { get; set; }
    public string? QuotedText { get; set; }
    public string? Note { get; set; }
    public string? Color { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class EbookAddressVM
{
    public string BaseUrl { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
}

public class BookPagesVM
{
    public Guid BookId { get; set; }
    public Guid FileId { get; set; }
    public int StartPage { get; set; }
    public DateTime ExpiresAt { get; set; }
    public List<BookPageImageVM> Pages { get; set; } = [];
    public List<BookContentsEntryVM> Contents { get; set; } = [];
}

public class BookPageImageVM
{
    public int Index { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool IsDoublePage { get; set; }
    public string SmallUrl { get; set; } = string.Empty;
    public string MediumUrl { get; set; } = string.Empty;
    public string LargeUrl { get; set; } = string.Empty;
    public string ZoomUrl { get; set; } = string.Empty;
}

public class BookContentsEntryVM
{
    public string Title { get; set; } = string.Empty;
    public int PageIndex { get; set; }
    public int Depth { get; set; }
}

public class UnreadableBookFileVM
{
    public string FilePath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime FoundAt { get; set; }
}

public class BookStreamVM
{
    public string Url { get; set; } = string.Empty;
    public BookStreamKind Kind { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public double LengthSeconds { get; set; }
    public double Speed { get; set; } = 1;
    public DateTime ExpiresAt { get; set; }
}

public enum BookStreamKind
{
    File,
    Hls
}

public class BookReadAlongVM
{
    public ReadAlongStatus Status { get; set; }
    public double? Progress { get; set; }
    public double? Coverage { get; set; }
    public bool MayBeAnotherEdition { get; set; }
    public bool CanBeMade { get; set; }
    public bool IsOffForLibrary { get; set; }
    public string? Error { get; set; }
}

public class ReadAlongOverviewVM
{
    public bool IsOn { get; set; }
    public bool CanListen { get; set; }
    public string Model { get; set; } = string.Empty;
    public string ModelsFolder { get; set; } = string.Empty;
    public List<SpeechModelVM> Models { get; set; } = [];
    public int Books { get; set; }
    public int Ready { get; set; }
    public int Waiting { get; set; }
    public int Failed { get; set; }
    public List<ReadAlongProblemVM> Problems { get; set; } = [];
}

public class SpeechModelVM
{
    public string Id { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public bool IsDownloaded { get; set; }
}

public class ReadAlongProblemVM
{
    public Guid EbookId { get; set; }
    public Guid AudiobookId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Narrators { get; set; }
    public ReadAlongStatus Status { get; set; }
    public double? Coverage { get; set; }
    public string? Error { get; set; }
}

public class BookPlaceVM
{
    public double PositionSeconds { get; set; }
    public string? Locator { get; set; }
    public double Progress { get; set; }
    public bool IsExact { get; set; }
    public DateTime? ReadAt { get; set; }
}

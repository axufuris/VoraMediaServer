using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Domain.Entities.Books;

public class Book : MediaItem
{
    public BookFormat Format { get; set; }

    public string? Subtitle { get; set; }
    public string? Authors { get; set; }
    public string? Narrators { get; set; }

    public string? Isbn { get; set; }
    public string? Asin { get; set; }
    public string? OpenLibraryWorkId { get; set; }
    public List<string>? WorkIds { get; set; }

    public string? Publisher { get; set; }
    public List<string>? GenreNames { get; set; }
    public string? Language { get; set; }
    public int? PageCount { get; set; }
    public double? LengthSeconds { get; set; }
    public bool IsAbridged { get; set; }
    public bool IsProtected { get; set; }

    public string? FolderPath { get; set; }

    public Guid? SeriesId { get; set; }
    public virtual BookSeries? Series { get; set; }
    public decimal? SeriesPosition { get; set; }
    public bool IsSeriesFromFile { get; set; }

    public Guid? WorkId { get; set; }
    public virtual BookWork? Work { get; set; }
    public BookWorkLinkSource WorkLinkSource { get; set; }
}

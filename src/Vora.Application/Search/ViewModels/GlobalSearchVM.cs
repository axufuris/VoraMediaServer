using Vora.Application.Books.ViewModels;
using Vora.Application.VideoPeople.ViewModels;

namespace Vora.Application.Search.ViewModels;

public class GlobalSearchVM
{
    public string Query { get; set; } = string.Empty;
    public IEnumerable<MediaSearchResultVM> Movies { get; set; } = new List<MediaSearchResultVM>();
    public IEnumerable<MediaSearchResultVM> TvShows { get; set; } = new List<MediaSearchResultVM>();
    public IEnumerable<ActorSearchResultVM> Actors { get; set; } = new List<ActorSearchResultVM>();
    public IEnumerable<CollectionSearchResultVM> Collections { get; set; } = new List<CollectionSearchResultVM>();
    public IEnumerable<MusicSearchResultVM> Music { get; set; } = new List<MusicSearchResultVM>();
    public IEnumerable<BookListItemVM> Books { get; set; } = new List<BookListItemVM>();
    public IEnumerable<BookListItemVM> Audiobooks { get; set; } = new List<BookListItemVM>();
    public IEnumerable<ComicSearchResultVM> Comics { get; set; } = new List<ComicSearchResultVM>();
    public IEnumerable<BookPersonSearchResultVM> BookPeople { get; set; } = new List<BookPersonSearchResultVM>();
    public IEnumerable<VideoPersonVM> People { get; set; } = new List<VideoPersonVM>();
    public IEnumerable<LiveTvSearchResultVM> LiveTv { get; set; } = new List<LiveTvSearchResultVM>();
}

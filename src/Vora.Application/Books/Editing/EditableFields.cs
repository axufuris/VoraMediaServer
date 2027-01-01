using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;

namespace Vora.Application.Books.Editing;

public static class EditableFields
{
    private static readonly string[] Shared =
    [
        nameof(MediaItem.Title), nameof(MediaItem.SortTitle), nameof(MediaItem.Overview), nameof(MediaItem.ReleaseDate), nameof(MediaItem.ContentRating), nameof(MediaItem.PosterUrl)
    ];

    public static readonly IReadOnlyList<string> Book =
    [
        .. Shared, nameof(Domain.Entities.Books.Book.Subtitle), nameof(Domain.Entities.Books.Book.Publisher), nameof(Domain.Entities.Books.Book.Language),
        nameof(Domain.Entities.Books.Book.GenreNames), nameof(Domain.Entities.Books.Book.Series), nameof(MediaItem.Cast)
    ];

    public static readonly IReadOnlyList<string> ComicSeries =
        [.. Shared, nameof(Domain.Entities.Comics.ComicSeries.Publisher), nameof(Domain.Entities.Comics.ComicSeries.Direction)];

    public static readonly IReadOnlyList<string> ComicIssue =
    [
        .. Shared, nameof(Domain.Entities.Comics.ComicIssue.StoryTitle), nameof(Domain.Entities.Comics.ComicIssue.Publisher), nameof(Domain.Entities.Comics.ComicIssue.Direction),
        nameof(MediaItem.Keywords), nameof(MediaItem.Cast)
    ];
}

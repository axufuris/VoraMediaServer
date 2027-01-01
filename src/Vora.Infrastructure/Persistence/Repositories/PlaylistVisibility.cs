using Vora.Application.Media.SmartPlaylists;
using Vora.Application.Media;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Playlists;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Extensions;

namespace Vora.Infrastructure.Persistence.Repositories;

// Which of a manual playlist's items a profile may see. A manual playlist holds
// fixed items that its OWNER chose, so once playlists can be shared the viewer's
// parental controls have to be applied to them — a child opening an adult's
// shared playlist must see what their own library would show them and nothing
// more. That covers the items, the count and the poster mosaic alike; a mosaic
// built from every item would put a restricted film's poster in the header even
// with the film itself hidden.
//
// Built from the two rules everything else uses — video browsing's for films and
// episodes, MusicAccessQuery's for tracks — rather than a third.
internal static class PlaylistVisibility
{
    public static IQueryable<Guid> VisibleMediaIds(VoraDbContext context, PlaylistAccessFilter access)
    {
        var video = context.MediaItems
            .ApplyAccessFilters(
                access.HasAllLibraryAccess,
                access.AllowedLibraryIds,
                access.AllowedMovieRatings,
                access.AllowedTvRatings,
                access.BlockUnratedContent)
            .Where(m => !(m is Track))
            .Select(m => m.Id);

        var tracks = context.Tracks
            .ApplyMusicAccess(access.Music)
            .Select(t => t.Id);

        var visible = video.Concat(tracks);
        return access.ReadingTypes.Count == 0 ? visible : visible.Concat(ReadingVisibleTo(context, access).Select(m => m.Id));
    }

    public static IQueryable<MediaItem> ReadingVisibleTo(VoraDbContext context, PlaylistAccessFilter access)
    {
        var books = access.ReadingTypes.Contains(PlaylistMediaType.Books);
        var audiobooks = access.ReadingTypes.Contains(PlaylistMediaType.Audiobooks);
        var comics = access.ReadingTypes.Contains(PlaylistMediaType.Comics);
        return context.MediaItems
            .Where(MediaAccessRules.Openable(access.Reading))
            .Where(m => (books && m is Book && ((Book)m).Format == BookFormat.EBook)
                || (audiobooks && m is Book && ((Book)m).Format == BookFormat.Audiobook)
                || (comics && m is ComicIssue));
    }
}

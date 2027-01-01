using Vora.Application.Media.SmartPlaylists;
using Vora.Domain.Entities.Playlists;

namespace Vora.Api.Extensions;

public static class PlaylistAccess
{
    public static PlaylistAccessFilter GetPlaylistAccess(this HttpRequest request)
    {
        var access = request.HttpContext.User.GetPlaylistAccessFilter();
        return request.ClientShows(ClientCapabilities.ReadingPlaylists)
            ? access with { Reading = request.HttpContext.User.GetMediaAccessFilter(), ReadingTypes = PlaylistMediaTypes.Reading.Where(t => request.ClientShows(CapabilityFor(t))).ToList() }
            : access;
    }

    private static string CapabilityFor(PlaylistMediaType type) => type switch
    {
        PlaylistMediaType.Books => ClientCapabilities.Ebooks,
        PlaylistMediaType.Audiobooks => ClientCapabilities.Audiobooks,
        _ => ClientCapabilities.Comics
    };
}

using System.Text.Json.Serialization;

namespace Vora.Domain.Entities.Playlists;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PlaylistMediaType
{
    Mixed = 0,
    Music = 1,
    Movies = 2,
    Shows = 3,
    Books = 4,
    Audiobooks = 5,
    Comics = 6
}

public static class PlaylistMediaTypes
{
    public static IReadOnlyList<PlaylistMediaType> Reading { get; } = [PlaylistMediaType.Books, PlaylistMediaType.Audiobooks, PlaylistMediaType.Comics];

    public static bool IsReading(this PlaylistMediaType type) => type is PlaylistMediaType.Books or PlaylistMediaType.Audiobooks or PlaylistMediaType.Comics;
}

namespace Vora.Plugins.Dtos;

public sealed record KnownMusicFile(string FilePath, AlbumHandle Album, MediaItemHandle Track, int TrackFileCount);

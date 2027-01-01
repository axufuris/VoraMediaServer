import type { PlaylistMediaType } from '../api/Music/smartPlaylistService';

export type ReadingPlaylistType = Extract<PlaylistMediaType, 'Books' | 'Audiobooks' | 'Comics'>;

export const READING_PLAYLIST_TYPES: readonly ReadingPlaylistType[] = ['Books', 'Audiobooks', 'Comics'];

const LIBRARY_TYPES: Record<ReadingPlaylistType, string> = { Books: 'EBook', Audiobooks: 'Audiobook', Comics: 'Comic' };

const TITLES: Record<ReadingPlaylistType, [string, string]> = {
    Books: ['book', 'books'],
    Audiobooks: ['audiobook', 'audiobooks'],
    Comics: ['comic', 'comics'],
};

export const isReadingPlaylist = (type: PlaylistMediaType): type is ReadingPlaylistType =>
    READING_PLAYLIST_TYPES.some(each => each === type);

export function offeredReadingTypes(libraryTypes: (string | undefined)[], playlistTypes: PlaylistMediaType[]): ReadingPlaylistType[] {
    return READING_PLAYLIST_TYPES.filter(type => libraryTypes.includes(LIBRARY_TYPES[type]) || playlistTypes.includes(type));
}

export const readingCount = (type: ReadingPlaylistType, count: number): string =>
    `${count.toLocaleString()} ${TITLES[type][count === 1 ? 0 : 1]}`;

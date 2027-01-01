import { describe, expect, it } from 'vitest';
import { isReadingPlaylist, offeredReadingTypes, readingCount } from './playlistTypes';

describe('reading playlists', () => {
    it('offers a type once the server has that library or a playlist of it', () => {
        expect(offeredReadingTypes(['Movie', 'Comic'], ['Music', 'Books'])).toEqual(['Books', 'Comics']);
        expect(offeredReadingTypes(['Movie'], ['Mixed'])).toEqual([]);
    });

    it('tells them from the others and counts their titles', () => {
        expect(isReadingPlaylist('Audiobooks')).toBe(true);
        expect(isReadingPlaylist('Mixed')).toBe(false);
        expect(readingCount('Comics', 1)).toBe('1 comic');
        expect(readingCount('Books', 2)).toBe('2 books');
    });
});

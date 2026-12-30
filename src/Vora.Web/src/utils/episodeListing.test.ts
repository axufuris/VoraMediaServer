import { describe, expect, it } from 'vitest';
import type { Episode, MediaItem } from '../api/Media/mediaService';
import { episodesAsListed, listsEpisodes } from './episodeListing';

const episode = (seasonNumber: number | undefined, episodeNumber: number): Episode =>
    ({ id: `${seasonNumber}x${episodeNumber}`, title: '', seasonNumber, episodeNumber });
const media = (over: Partial<MediaItem>): MediaItem => ({ id: 'm', title: '', type: 'TvShow', libraryId: 'l', collectionIds: [], ...over });

describe('episodesAsListed', () => {
    const show = [episode(1, 1), episode(1, 2), episode(2, 1), episode(0, 1), episode(0, 2)];

    it('keeps the watching order unless the library lists newest first', () => {
        expect(episodesAsListed(show, false)).toBe(show);
        expect(episodesAsListed(show, undefined)).toBe(show);
    });

    it('turns the seasons round and keeps the specials last', () => {
        expect(episodesAsListed(show, true).map(e => e.id)).toEqual(['2x1', '1x2', '1x1', '0x2', '0x1']);
        expect(show[0].id).toBe('1x1');
    });

    it('turns one season round, and the specials page too', () => {
        expect(episodesAsListed([episode(undefined, 1), episode(undefined, 2)], true).map(e => e.episodeNumber)).toEqual([2, 1]);
        expect(episodesAsListed([episode(0, 1), episode(0, 2)], true).map(e => e.episodeNumber)).toEqual([2, 1]);
    });
});

describe('listsEpisodes', () => {
    it('is a season, or a show whose library hides seasons', () => {
        expect(listsEpisodes(media({ type: 'Season' }))).toBe(true);
        expect(listsEpisodes(media({ episodesOnShow: true }))).toBe(true);
        expect(listsEpisodes(media({}))).toBe(false);
        expect(listsEpisodes(media({ type: 'Episode', episodesOnShow: true }))).toBe(false);
        expect(listsEpisodes(null)).toBe(false);
    });
});

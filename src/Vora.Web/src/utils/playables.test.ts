import { describe, expect, it, vi } from 'vitest';
import { artistTrackPlayable, trackPlayable } from './playables';

vi.mock('./serverVault', () => ({ serverVault: { getServer: () => ({ id: 's1', url: 'https://vora.test' }), getActiveServer: () => ({ id: 's1', url: 'https://vora.test' }) } }));

describe('song playables', () => {
    it('carry the artist and album as their own fields', () => {
        const song = artistTrackPlayable({ id: 't1', title: 'Adam’s Song', artist: 'blink-182', albumTitle: 'Enema of the State', trackNumber: 1, isLiked: false }, 's1');

        expect(song).toMatchObject({ subtitle: 'blink-182 — Enema of the State', artist: 'blink-182', album: 'Enema of the State' });
    });

    it('credit the artist a list is showing over the song’s own tag', () => {
        const song = artistTrackPlayable({ id: 't1', title: 'Feat', artist: 'Guest, Host', albumTitle: 'Record', trackNumber: 1, isLiked: false }, 's1', undefined, 'Host');

        expect(song).toMatchObject({ artist: 'Host', album: 'Record' });
    });

    it('give a library song an artist and no album', () => {
        const song = trackPlayable({ id: 't2', title: 'Untitled', type: 'Track', libraryId: 'l1', artist: 'Unknown' }, 's1');

        expect(song).toMatchObject({ artist: 'Unknown', album: '' });
    });
});

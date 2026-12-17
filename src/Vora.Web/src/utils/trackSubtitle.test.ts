import { describe, it, expect } from 'vitest';
import { songCredits, songCreditsOf, trackSubtitle } from './trackSubtitle';

describe('track subtitle', () => {
    it('joins artist and album', () => {
        expect(trackSubtitle('blink-182', 'Cheshire Cat')).toBe('blink-182 — Cheshire Cat');
    });

    // The reported case: no artist left a leading separator.
    it.each([undefined, null, '', '   '])('drops a missing artist (%s) without a leading dash', artist => {
        expect(trackSubtitle(artist, 'Cheshire Cat')).toBe('Cheshire Cat');
    });

    it.each([undefined, null, ''])('drops a missing album (%s) without a trailing dash', album => {
        expect(trackSubtitle('blink-182', album)).toBe('blink-182');
    });

    it('is empty when both are missing', () => {
        expect(trackSubtitle(undefined, null)).toBe('');
    });

    it('trims each part', () => {
        expect(trackSubtitle('  blink-182 ', ' Cheshire Cat  ')).toBe('blink-182 — Cheshire Cat');
    });

    it('keeps a separator that is part of a name', () => {
        expect(trackSubtitle('Artist — Band', 'Album')).toBe('Artist — Band — Album');
    });
});

describe('song credits', () => {
    it('keeps the artist and album apart, trimmed and never missing', () => {
        expect(songCredits(' blink-182 ', 'Cheshire Cat')).toEqual({ artist: 'blink-182', album: 'Cheshire Cat' });
        expect(songCredits(undefined, null)).toEqual({ artist: '', album: '' });
    });

    it('reads them from the fields a song was built with, over its subtitle', () => {
        expect(songCreditsOf({ subtitle: 'Liked Songs', artist: 'blink-182', album: '' })).toEqual({ artist: 'blink-182', album: '' });
        expect(songCreditsOf({ subtitle: 'Artist — Band — Album', artist: 'Artist — Band', album: 'Album' })).toEqual({ artist: 'Artist — Band', album: 'Album' });
    });

    it('falls back to splitting the subtitle of a song built without them', () => {
        expect(songCreditsOf({ subtitle: 'blink-182 — Cheshire Cat' })).toEqual({ artist: 'blink-182', album: 'Cheshire Cat' });
        expect(songCreditsOf({})).toEqual({ artist: '', album: '' });
    });
});

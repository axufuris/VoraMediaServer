import { describe, expect, it } from 'vitest';
import { markedTrackClass, trackMark } from './trackMark';

describe('the mark on a song row', () => {
    it('is the song playing, the song paused or the song a list stopped on, in that order', () => {
        expect(trackMark(true, true, true)).toBe('playing');
        expect(trackMark(true, false, false)).toBe('paused');
        expect(trackMark(false, false, true)).toBe('resume');
        expect(trackMark(false, true, false)).toBeUndefined();
    });

    it('draws every marked row the same way and leaves the rest alone', () => {
        expect(markedTrackClass('playing')).toBe('vora-track-marked');
        expect(markedTrackClass('resume')).toBe('vora-track-marked');
        expect(markedTrackClass(undefined)).toBe('');
    });
});

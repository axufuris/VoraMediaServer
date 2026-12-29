import { describe, it, expect } from 'vitest';
import { playerCoversPage, usesNowPlayingScreen } from './nowPlayingScreen';

describe('which media gets the now-playing screen', () => {
    it('sends music to the now-playing screen', () => {
        expect(usesNowPlayingScreen({ playbackContextType: 'Music' })).toBe(true);
    });

    // These still expand into their own layouts; routing them to the music
    // screen would show a queue and lyrics for a live station.
    it.each(['LiveRadio', 'Podcast', 'Movie', 'Episode', 'LiveTv'])('keeps %s on its own player', type => {
        expect(usesNowPlayingScreen({ playbackContextType: type })).toBe(false);
    });

    it.each([null, undefined, {}])('treats %s as not music', media => {
        expect(usesNowPlayingScreen(media)).toBe(false);
    });

    it('is exact about the type name', () => {
        expect(usesNowPlayingScreen({ playbackContextType: 'music' })).toBe(false);
    });
});

describe('whether the player covers the page', () => {
    const video = { playbackContextType: 'Movie' };
    const song = { playbackContextType: 'Music' };

    it.each([
        ['nothing playing', null, false, false, false],
        ['a video in the mini bar', video, true, false, false],
        ['a video full size', video, false, false, true],
        ['music in its bar', song, true, false, false],
        ['music in its bar with the flag the bar ignores', song, false, false, false],
        ['music on its full screen', song, true, true, true],
    ] as const)('%s', (_, currentMedia, isMinimized, isFullscreen, covers) => {
        expect(playerCoversPage({ currentMedia, isMinimized, isFullscreen })).toBe(covers);
    });
});

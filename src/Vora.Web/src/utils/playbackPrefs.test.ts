import { beforeEach, describe, expect, it } from 'vitest';
import { playbackPrefsToSave, readAutoPlayTrailers, readContinueWatchingTiles, readTitleLogos, serializeStoredPlaybackPrefs, storePlaybackPrefs, storedPlaybackPrefsOf, type StoredPlaybackPrefs } from './playbackPrefs';

const prefs: StoredPlaybackPrefs = { bitrate: 20, maxResolution: 1080, maxAudioChannels: 6, skipBackSeconds: 30, skipForwardSeconds: 15, volumeStepPercent: 2, autoPlayTrailers: true, titleLogos: true, continueWatchingTiles: 'Posters' };

beforeEach(() => localStorage.clear());

describe('playback prefs kept on this device', () => {
    it('are the eight settings the readers look for, in one order', () => {
        expect(serializeStoredPlaybackPrefs(prefs)).toBe('{"bitrate":20,"maxResolution":1080,"maxAudioChannels":6,"skipBackSeconds":30,"skipForwardSeconds":15,"volumeStepPercent":2,"autoPlayTrailers":true,"titleLogos":true,"continueWatchingTiles":"Posters"}');
    });

    it('go to the server without the tile style until it is picked, so the device follows the server default', () => {
        expect(JSON.parse(playbackPrefsToSave(prefs, false))).not.toHaveProperty('continueWatchingTiles');
        expect(JSON.parse(playbackPrefsToSave(prefs, false)).bitrate).toBe(20);
        expect(JSON.parse(playbackPrefsToSave({ ...prefs, continueWatchingTiles: 'Wide' }, true)).continueWatchingTiles).toBe('Wide');
    });

    it('take skip back and forward from the server, or the one step an older server sends as both unless it is 10', () => {
        const server = { bitrate: 20, maxResolution: 1080, maxAudioChannels: 6, volumeStepPercent: 2, autoPlayTrailers: true };

        expect(storedPlaybackPrefsOf({ ...server, skipBackSeconds: 30, skipForwardSeconds: 15, seekStepSeconds: 30 })).toEqual(prefs);
        expect(storedPlaybackPrefsOf({ ...server, seekStepSeconds: 5 })).toEqual({ ...prefs, skipBackSeconds: 5, skipForwardSeconds: 5 });
        expect(storedPlaybackPrefsOf({ ...server, seekStepSeconds: 10 })).toEqual({ ...prefs, skipBackSeconds: 10, skipForwardSeconds: 30 });
    });

    it('take the tile style from the server, as posters from a server that sends none', () => {
        const server = { bitrate: 20, maxResolution: 1080, maxAudioChannels: 6, skipBackSeconds: 30, skipForwardSeconds: 15, volumeStepPercent: 2, autoPlayTrailers: true };

        expect(storedPlaybackPrefsOf({ ...server, continueWatchingTiles: 'Wide' }).continueWatchingTiles).toBe('Wide');
        expect(storedPlaybackPrefsOf(server).continueWatchingTiles).toBe('Posters');
    });

    it('leave out whatever else the server sends beside them', () => {
        const withSounds = { ...prefs, soundOnClick: false, soundOnMove: false, confirmExit: false };

        expect(serializeStoredPlaybackPrefs(withSounds)).toBe(serializeStoredPlaybackPrefs(prefs));
    });

    it('are stored under the profile and device, and say whether that changed anything', () => {
        expect(storePlaybackPrefs('p', 'd', prefs)).toBe(true);
        expect(localStorage.getItem('playback_prefs_p_d')).toBe(serializeStoredPlaybackPrefs(prefs));
        expect(storePlaybackPrefs('p', 'd', prefs)).toBe(false);
        expect(storePlaybackPrefs('p', 'd', { ...prefs, bitrate: 0 })).toBe(true);
    });

    it('replace the bare 0 an older build wrote when the server had nothing', () => {
        localStorage.setItem('playback_prefs_p_d', '0');

        expect(storePlaybackPrefs('p', 'd', prefs)).toBe(true);
        expect(JSON.parse(localStorage.getItem('playback_prefs_p_d') ?? '')).toEqual(prefs);
    });
});

describe('whether title pages show logos on this device', () => {
    it('follow what the server last sent for the profile and device, as on from a server that sends none', () => {
        const server = { bitrate: 20, maxResolution: 1080, maxAudioChannels: 6, skipBackSeconds: 30, skipForwardSeconds: 15, volumeStepPercent: 2, autoPlayTrailers: true };
        storePlaybackPrefs('p', 'd', storedPlaybackPrefsOf({ ...server, titleLogos: false }));

        expect(readTitleLogos('p', 'd')).toBe(false);
        expect(readTitleLogos('other', 'd')).toBe(true);
        expect(storedPlaybackPrefsOf(server).titleLogos).toBe(true);
    });

    it('read as on before anything is saved, from an older build, or from a broken value', () => {
        expect(readTitleLogos('p', 'd')).toBe(true);

        localStorage.setItem('playback_prefs_p_d', '{"bitrate":20}');
        expect(readTitleLogos('p', 'd')).toBe(true);

        localStorage.setItem('playback_prefs_p_d', '{not json');
        expect(readTitleLogos('p', 'd')).toBe(true);
    });
});

describe('whether trailers play on this device', () => {
    it('follow what the server last sent for the profile and device', () => {
        storePlaybackPrefs('p', 'd', { ...prefs, autoPlayTrailers: false });

        expect(readAutoPlayTrailers('p', 'd')).toBe(false);
        expect(readAutoPlayTrailers('other', 'd')).toBe(true);
    });

    it('read as on before anything is saved, from an older build, or from a broken value', () => {
        expect(readAutoPlayTrailers('p', 'd')).toBe(true);

        localStorage.setItem('playback_prefs_p_d', '{"bitrate":20}');
        expect(readAutoPlayTrailers('p', 'd')).toBe(true);

        localStorage.setItem('playback_prefs_p_d', '0');
        expect(readAutoPlayTrailers('p', 'd')).toBe(true);

        localStorage.setItem('playback_prefs_p_d', '{not json');
        expect(readAutoPlayTrailers('p', 'd')).toBe(true);
    });
});

describe('how Continue Watching is drawn on this device', () => {
    it('follows what the server last sent for the profile and device', () => {
        storePlaybackPrefs('p', 'd', { ...prefs, continueWatchingTiles: 'Wide' });

        expect(readContinueWatchingTiles('p', 'd')).toBe('Wide');
        expect(readContinueWatchingTiles('other', 'd')).toBeNull();
    });

    it('is unknown before anything is saved, from an older build, or from a broken value', () => {
        expect(readContinueWatchingTiles('p', 'd')).toBeNull();

        localStorage.setItem('playback_prefs_p_d', '{"bitrate":20}');
        expect(readContinueWatchingTiles('p', 'd')).toBeNull();

        localStorage.setItem('playback_prefs_p_d', '0');
        expect(readContinueWatchingTiles('p', 'd')).toBeNull();

        localStorage.setItem('playback_prefs_p_d', '{not json');
        expect(readContinueWatchingTiles('p', 'd')).toBeNull();
    });

    it('reads a style it does not know as posters, and the server\'s name in any case', () => {
        localStorage.setItem('playback_prefs_p_d', '{"continueWatchingTiles":"Huge"}');
        expect(readContinueWatchingTiles('p', 'd')).toBe('Posters');

        localStorage.setItem('playback_prefs_p_d', '{"continueWatchingTiles":"wide"}');
        expect(readContinueWatchingTiles('p', 'd')).toBe('Wide');
    });
});

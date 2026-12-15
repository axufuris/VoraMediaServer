import { beforeEach, describe, expect, it } from 'vitest';
import { readAutoPlayTrailers, serializePlaybackPrefs, storePlaybackPrefs, storedPlaybackPrefsOf, type StoredPlaybackPrefs } from './playbackPrefs';

const prefs: StoredPlaybackPrefs = { bitrate: 20, maxResolution: 1080, maxAudioChannels: 6, skipBackSeconds: 30, skipForwardSeconds: 15, volumeStepPercent: 2, autoPlayTrailers: true };

beforeEach(() => localStorage.clear());

describe('playback prefs kept on this device', () => {
    it('are the seven settings the readers look for, in one order', () => {
        expect(serializePlaybackPrefs(prefs)).toBe('{"bitrate":20,"maxResolution":1080,"maxAudioChannels":6,"skipBackSeconds":30,"skipForwardSeconds":15,"volumeStepPercent":2,"autoPlayTrailers":true}');
    });

    it('take skip back and forward from the server, or the one step an older server sends as both unless it is 10', () => {
        const server = { bitrate: 20, maxResolution: 1080, maxAudioChannels: 6, volumeStepPercent: 2, autoPlayTrailers: true };

        expect(storedPlaybackPrefsOf({ ...server, skipBackSeconds: 30, skipForwardSeconds: 15, seekStepSeconds: 30 })).toEqual(prefs);
        expect(storedPlaybackPrefsOf({ ...server, seekStepSeconds: 5 })).toEqual({ ...prefs, skipBackSeconds: 5, skipForwardSeconds: 5 });
        expect(storedPlaybackPrefsOf({ ...server, seekStepSeconds: 10 })).toEqual({ ...prefs, skipBackSeconds: 10, skipForwardSeconds: 30 });
    });

    it('leave out whatever else the server sends beside them', () => {
        const withSounds = { ...prefs, soundOnClick: false, soundOnMove: false, confirmExit: false };

        expect(serializePlaybackPrefs(withSounds)).toBe(serializePlaybackPrefs(prefs));
    });

    it('are stored under the profile and device, and say whether that changed anything', () => {
        expect(storePlaybackPrefs('p', 'd', prefs)).toBe(true);
        expect(localStorage.getItem('playback_prefs_p_d')).toBe(serializePlaybackPrefs(prefs));
        expect(storePlaybackPrefs('p', 'd', prefs)).toBe(false);
        expect(storePlaybackPrefs('p', 'd', { ...prefs, bitrate: 0 })).toBe(true);
    });

    it('replace the bare 0 an older build wrote when the server had nothing', () => {
        localStorage.setItem('playback_prefs_p_d', '0');

        expect(storePlaybackPrefs('p', 'd', prefs)).toBe(true);
        expect(JSON.parse(localStorage.getItem('playback_prefs_p_d') ?? '')).toEqual(prefs);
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

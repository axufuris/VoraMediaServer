import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, renderHook } from '@testing-library/react';
import { useContinueWatchingTiles } from './useContinueWatchingTiles';
import { announcePlaybackPrefsChanged } from '../utils/playbackPrefsEvents';
import { markPlaybackPrefsUnread } from '../utils/playbackPrefs';

vi.mock('../utils/hardwareScanner', () => ({
    getCurrentProfileDeviceIds: (serverId?: string) => ({ profileId: serverId === 'second' ? 'guest' : 'profile', deviceId: 'device' }),
}));

const prefs = (continueWatchingTiles: string) =>
    JSON.stringify({ bitrate: 0, maxResolution: 0, maxAudioChannels: 0, skipBackSeconds: 10, skipForwardSeconds: 30, volumeStepPercent: 5, autoPlayTrailers: true, continueWatchingTiles });

describe('useContinueWatchingTiles', () => {
    beforeEach(() => localStorage.clear());
    afterEach(() => localStorage.clear());

    it('is unknown on a device with nothing stored until the server answers, and posters when it cannot be asked', () => {
        const { result } = renderHook(() => useContinueWatchingTiles());
        expect(result.current).toBeNull();

        act(() => {
            markPlaybackPrefsUnread('profile', 'device');
            announcePlaybackPrefsChanged();
        });
        expect(result.current).toBe('Posters');
    });

    it('follows the style when the server copy arrives or Settings saves it', () => {
        localStorage.setItem('playback_prefs_profile_device', prefs('Posters'));
        const { result } = renderHook(() => useContinueWatchingTiles());
        expect(result.current).toBe('Posters');

        act(() => {
            localStorage.setItem('playback_prefs_profile_device', prefs('Wide'));
            announcePlaybackPrefsChanged();
        });
        expect(result.current).toBe('Wide');
    });

    it('reads the profile that is signed in on the server the page is for', () => {
        localStorage.setItem('playback_prefs_profile_device', prefs('Wide'));
        localStorage.setItem('playback_prefs_guest_device', prefs('Posters'));

        expect(renderHook(() => useContinueWatchingTiles()).result.current).toBe('Wide');
        expect(renderHook(() => useContinueWatchingTiles('second')).result.current).toBe('Posters');
    });
});

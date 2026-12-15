import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, renderHook } from '@testing-library/react';
import { useAutoPlayTrailers } from './useAutoPlayTrailers';
import { announcePlaybackPrefsChanged } from '../utils/playbackPrefsEvents';

vi.mock('../utils/hardwareScanner', () => ({
    getCurrentProfileDeviceIds: (serverId?: string) => ({ profileId: serverId === 'second' ? 'guest' : 'profile', deviceId: 'device' }),
}));

const prefs = (autoPlayTrailers: boolean) =>
    JSON.stringify({ bitrate: 0, maxResolution: 0, maxAudioChannels: 0, skipBackSeconds: 10, skipForwardSeconds: 30, volumeStepPercent: 5, autoPlayTrailers });

describe('useAutoPlayTrailers', () => {
    beforeEach(() => localStorage.clear());
    afterEach(() => localStorage.clear());

    it('is on until the server says this profile has them off on this device', () => {
        const { result } = renderHook(() => useAutoPlayTrailers());
        expect(result.current).toBe(true);
    });

    it('follows the setting when the server copy arrives or Settings saves it', () => {
        localStorage.setItem('playback_prefs_profile_device', prefs(true));
        const { result } = renderHook(() => useAutoPlayTrailers());
        expect(result.current).toBe(true);

        act(() => {
            localStorage.setItem('playback_prefs_profile_device', prefs(false));
            announcePlaybackPrefsChanged();
        });
        expect(result.current).toBe(false);
    });

    it('reads the profile that is signed in on the server the page is for', () => {
        localStorage.setItem('playback_prefs_profile_device', prefs(false));
        localStorage.setItem('playback_prefs_guest_device', prefs(true));

        expect(renderHook(() => useAutoPlayTrailers()).result.current).toBe(false);
        expect(renderHook(() => useAutoPlayTrailers('second')).result.current).toBe(true);
    });
});

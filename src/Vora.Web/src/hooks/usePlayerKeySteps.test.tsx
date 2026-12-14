import { afterEach, describe, expect, it } from 'vitest';
import { act, renderHook } from '@testing-library/react';
import { usePlayerKeySteps } from './usePlayerKeySteps';
import { StorageKeys } from '../utils/storageKeys';
import { serverVault } from '../utils/serverVault';
import { announcePlaybackPrefsChanged } from '../utils/playbackPrefsEvents';

const tokenFor = (profileId: string) => `header.${btoa(JSON.stringify({ sub: profileId }))}.signature`;

afterEach(() => localStorage.clear());

describe('usePlayerKeySteps', () => {
    it('goes back 10 seconds and forward 30 with nothing saved', () => {
        const { result } = renderHook(() => usePlayerKeySteps());

        expect(result.current).toEqual({ backSeconds: 10, forwardSeconds: 30, volumePercent: 5 });
    });

    it('follows a change to this device settings while it is shown', () => {
        localStorage.setItem(StorageKeys.deviceId, 'device');
        const { result } = renderHook(() => usePlayerKeySteps());

        localStorage.setItem(StorageKeys.playbackPrefs('unknown', 'device'), JSON.stringify({ skipBackSeconds: 5, skipForwardSeconds: 15 }));
        act(() => announcePlaybackPrefsChanged());

        expect(result.current).toMatchObject({ backSeconds: 5, forwardSeconds: 15 });
    });

    it('reads the steps of the profile on the server the media plays from', () => {
        localStorage.setItem(StorageKeys.deviceId, 'device');
        localStorage.setItem(StorageKeys.profileToken, tokenFor('profile-1'));
        serverVault.addOrUpdateServer({ id: 'second', name: 'Second', url: 'http://second', token: tokenFor('profile-2'), profileId: 'profile-2', isAdmin: false });
        localStorage.setItem(StorageKeys.playbackPrefs('profile-1', 'device'), JSON.stringify({ skipBackSeconds: 15, skipForwardSeconds: 15 }));
        localStorage.setItem(StorageKeys.playbackPrefs('profile-2', 'device'), JSON.stringify({ skipBackSeconds: 30, skipForwardSeconds: 5 }));

        expect(renderHook(() => usePlayerKeySteps('second')).result.current).toMatchObject({ backSeconds: 30, forwardSeconds: 5 });
        expect(renderHook(() => usePlayerKeySteps()).result.current).toMatchObject({ backSeconds: 15, forwardSeconds: 15 });
    });
});

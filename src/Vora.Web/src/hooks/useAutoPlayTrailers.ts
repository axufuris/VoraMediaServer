import { useSyncExternalStore } from 'react';
import { getCurrentProfileDeviceIds } from '../utils/hardwareScanner';
import { readAutoPlayTrailers } from '../utils/playbackPrefs';
import { onPlaybackPrefsChanged } from '../utils/playbackPrefsEvents';

// The profile's trailers switch for this device, kept up to date as the
// server's copy arrives (usePlaybackPrefsSync) or Settings saves it.
export function useAutoPlayTrailers(serverId?: string): boolean {
    return useSyncExternalStore(onPlaybackPrefsChanged, () => {
        const { profileId, deviceId } = getCurrentProfileDeviceIds(serverId);
        return readAutoPlayTrailers(profileId, deviceId);
    });
}

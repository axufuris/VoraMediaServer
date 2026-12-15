import { useSyncExternalStore } from 'react';
import type { ContinueWatchingTiles } from '../api/Users/profileService';
import { getCurrentProfileDeviceIds } from '../utils/hardwareScanner';
import { readContinueWatchingTiles } from '../utils/playbackPrefs';
import { onPlaybackPrefsChanged } from '../utils/playbackPrefsEvents';

// How Home draws Continue Watching on this device, kept up to date as the
// server's copy arrives (usePlaybackPrefsSync) or Settings saves it.
export function useContinueWatchingTiles(serverId?: string): ContinueWatchingTiles {
    return useSyncExternalStore(onPlaybackPrefsChanged, () => {
        const { profileId, deviceId } = getCurrentProfileDeviceIds(serverId);
        return readContinueWatchingTiles(profileId, deviceId);
    });
}

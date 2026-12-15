import { useSyncExternalStore } from 'react';
import type { ContinueWatchingTiles } from '../api/Users/profileService';
import { getCurrentProfileDeviceIds } from '../utils/hardwareScanner';
import { playbackPrefsUnread, readContinueWatchingTiles } from '../utils/playbackPrefs';
import { onPlaybackPrefsChanged } from '../utils/playbackPrefsEvents';

// How Home draws Continue Watching on this device, kept up to date as the
// server's copy arrives (usePlaybackPrefsSync) or Settings saves it. Null on a
// device with no copy yet, until the server answers, so a device set to Wide
// never shows posters first; posters when the server could not be asked.
export function useContinueWatchingTiles(serverId?: string): ContinueWatchingTiles | null {
    return useSyncExternalStore(onPlaybackPrefsChanged, () => {
        const { profileId, deviceId } = getCurrentProfileDeviceIds(serverId);
        return readContinueWatchingTiles(profileId, deviceId) ?? (playbackPrefsUnread(profileId, deviceId) ? 'Posters' : null);
    });
}

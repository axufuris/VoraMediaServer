import { useSyncExternalStore } from 'react';
import { getCurrentProfileDeviceIds } from '../utils/hardwareScanner';
import { readTitleLogos } from '../utils/playbackPrefs';
import { onPlaybackPrefsChanged } from '../utils/playbackPrefsEvents';

export function useTitleLogos(serverId?: string): boolean {
    return useSyncExternalStore(onPlaybackPrefsChanged, () => {
        const { profileId, deviceId } = getCurrentProfileDeviceIds(serverId);
        return readTitleLogos(profileId, deviceId);
    });
}

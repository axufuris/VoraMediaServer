import { StorageKeys } from './storageKeys';

export interface StoredPlaybackPrefs {
    bitrate: number;
    maxResolution: number;
    maxAudioChannels: number;
    seekStepSeconds: number;
    volumeStepPercent: number;
    autoPlayTrailers: boolean;
}

export function serializePlaybackPrefs(prefs: StoredPlaybackPrefs): string {
    return JSON.stringify({
        bitrate: prefs.bitrate,
        maxResolution: prefs.maxResolution,
        maxAudioChannels: prefs.maxAudioChannels,
        seekStepSeconds: prefs.seekStepSeconds,
        volumeStepPercent: prefs.volumeStepPercent,
        autoPlayTrailers: prefs.autoPlayTrailers,
    });
}

// Whether a title page plays its trailer in place of its backdrop on this
// device. On unless the profile's settings for this device, as the server last
// sent them, say off; settings from before the switch, or an old bare number,
// read as on.
export function readAutoPlayTrailers(profileId: string, deviceId: string): boolean {
    try {
        const saved = localStorage.getItem(StorageKeys.playbackPrefs(profileId, deviceId));
        const prefs: { autoPlayTrailers?: boolean } | null = saved ? JSON.parse(saved) : null;
        return prefs?.autoPlayTrailers !== false;
    } catch {
        return true;
    }
}

export function storePlaybackPrefs(profileId: string, deviceId: string, prefs: StoredPlaybackPrefs): boolean {
    const key = StorageKeys.playbackPrefs(profileId, deviceId);
    const next = serializePlaybackPrefs(prefs);
    if (localStorage.getItem(key) === next) return false;
    localStorage.setItem(key, next);
    return true;
}

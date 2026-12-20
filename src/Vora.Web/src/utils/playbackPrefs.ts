import { StorageKeys } from './storageKeys';
import { skipStepsOf, type SavedSkipSteps } from './playerKeys';
import type { ContinueWatchingTiles } from '../api/Users/profileService';
import { continueWatchingTilesOf } from './continueWatchingTiles';

export interface StoredPlaybackPrefs {
    bitrate: number;
    maxResolution: number;
    maxAudioChannels: number;
    skipBackSeconds: number;
    skipForwardSeconds: number;
    volumeStepPercent: number;
    autoPlayTrailers: boolean;
    titleLogos: boolean;
    continueWatchingTiles: ContinueWatchingTiles;
}

export interface ServerPlaybackPrefs extends SavedSkipSteps {
    bitrate: number;
    maxResolution: number;
    maxAudioChannels: number;
    volumeStepPercent: number;
    autoPlayTrailers: boolean;
    titleLogos?: boolean;
    continueWatchingTiles?: ContinueWatchingTiles;
}

export function storedPlaybackPrefsOf(prefs: ServerPlaybackPrefs): StoredPlaybackPrefs {
    const skips = skipStepsOf(prefs);
    return {
        bitrate: prefs.bitrate,
        maxResolution: prefs.maxResolution,
        maxAudioChannels: prefs.maxAudioChannels,
        skipBackSeconds: skips.backSeconds,
        skipForwardSeconds: skips.forwardSeconds,
        volumeStepPercent: prefs.volumeStepPercent,
        autoPlayTrailers: prefs.autoPlayTrailers,
        titleLogos: prefs.titleLogos !== false,
        continueWatchingTiles: continueWatchingTilesOf(prefs.continueWatchingTiles),
    };
}

function pinnedPlaybackPrefs(prefs: StoredPlaybackPrefs) {
    return {
        bitrate: prefs.bitrate,
        maxResolution: prefs.maxResolution,
        maxAudioChannels: prefs.maxAudioChannels,
        skipBackSeconds: prefs.skipBackSeconds,
        skipForwardSeconds: prefs.skipForwardSeconds,
        volumeStepPercent: prefs.volumeStepPercent,
        autoPlayTrailers: prefs.autoPlayTrailers,
        titleLogos: prefs.titleLogos,
    };
}

export function serializeStoredPlaybackPrefs(prefs: StoredPlaybackPrefs): string {
    return JSON.stringify({ ...pinnedPlaybackPrefs(prefs), continueWatchingTiles: prefs.continueWatchingTiles });
}

// What Settings sends the server. The server keeps any key a save leaves out,
// so the tile style goes only once it is picked here: until then the device
// follows whatever the server's admin sets as the default.
export function playbackPrefsToSave(prefs: StoredPlaybackPrefs, tilesPicked: boolean): string {
    return JSON.stringify(tilesPicked ? { ...pinnedPlaybackPrefs(prefs), continueWatchingTiles: prefs.continueWatchingTiles } : pinnedPlaybackPrefs(prefs));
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

// Whether a title page shows the title's logo in place of its name on this
// device: on unless the server last said off for it.
export function readTitleLogos(profileId: string, deviceId: string): boolean {
    try {
        const saved = localStorage.getItem(StorageKeys.playbackPrefs(profileId, deviceId));
        const prefs: { titleLogos?: boolean } | null = saved ? JSON.parse(saved) : null;
        return prefs?.titleLogos !== false;
    } catch {
        return true;
    }
}

// How Home draws Continue Watching on this device, as the server last sent it.
// Null until a copy that holds it is stored: nothing yet on this device, or a
// copy from a build before the setting.
export function readContinueWatchingTiles(profileId: string, deviceId: string): ContinueWatchingTiles | null {
    try {
        const saved = localStorage.getItem(StorageKeys.playbackPrefs(profileId, deviceId));
        const prefs: { continueWatchingTiles?: string } | null = saved ? JSON.parse(saved) : null;
        return prefs?.continueWatchingTiles ? continueWatchingTilesOf(prefs.continueWatchingTiles) : null;
    } catch {
        return null;
    }
}

// The profiles and devices whose settings the server could not be asked for on
// this visit, so the stored copy (or nothing) is all there is to go on.
const unreadPlaybackPrefs = new Set<string>();

export function markPlaybackPrefsUnread(profileId: string, deviceId: string): void {
    unreadPlaybackPrefs.add(StorageKeys.playbackPrefs(profileId, deviceId));
}

export function playbackPrefsUnread(profileId: string, deviceId: string): boolean {
    return unreadPlaybackPrefs.has(StorageKeys.playbackPrefs(profileId, deviceId));
}

export function storePlaybackPrefs(profileId: string, deviceId: string, prefs: StoredPlaybackPrefs): boolean {
    const key = StorageKeys.playbackPrefs(profileId, deviceId);
    const next = serializeStoredPlaybackPrefs(prefs);
    if (localStorage.getItem(key) === next) return false;
    localStorage.setItem(key, next);
    return true;
}

import { userIdForServer } from '../api/client';
import { userService } from '../api/Users/userService';
import { browserTimeZone } from '../utils/serverSettingOptions';
import { downloadsBridge, readSaved, writeSaved } from './offlineMode';
import type { SavedHours } from './savedHours';

const PROFILE_TEXT = 'profile.json';

export interface SavedProfile {
    id: string;
    accountId: string;
    name: string;
    imageUrl: string | null;
    hasPin: boolean;
    hours: SavedHours;
}

export const readSavedProfile = (profileId: string): Promise<SavedProfile | null> => readSaved<SavedProfile>(profileId, null, PROFILE_TEXT);

export async function listSavedProfiles(): Promise<SavedProfile[]> {
    const ids = await downloadsBridge()?.profiles() ?? [];
    const profiles = await Promise.all(ids.map(readSavedProfile));
    return profiles.filter(profile => profile !== null);
}

export async function removeOtherAccounts(serverId?: string): Promise<void> {
    const accountId = userIdForServer(serverId);
    if (!accountId) return;
    for (const saved of await listSavedProfiles()) {
        if (saved.accountId.toLowerCase() !== accountId.toLowerCase()) await downloadsBridge()?.removeProfile(saved.id);
    }
}

export async function rememberProfiles(serverId?: string): Promise<void> {
    const bridge = downloadsBridge();
    const accountId = userIdForServer(serverId);
    if (!bridge || !accountId) return;
    const account = await userService.getUserAccount(accountId, serverId);
    for (const id of await bridge.profiles()) {
        const before = await readSavedProfile(id);
        const profile = account.profiles.find(each => each.id.toLowerCase() === id.toLowerCase());
        if (!profile) {
            if (before?.accountId === accountId) await bridge.removeProfile(id);
            continue;
        }
        if (!profile.hasPin) await bridge.rememberPin(id, null);
        await writeSaved<SavedProfile>(id, null, PROFILE_TEXT, {
            id,
            accountId,
            name: profile.name,
            imageUrl: profile.profileImageUrl ?? null,
            hasPin: profile.hasPin,
            hours: { timeZone: browserTimeZone() || 'UTC', blocks: profile.isAdmin ? [] : profile.accessSchedules ?? [] },
        });
    }
}

import { getDesktopBridge } from '../desktop/desktopPlayback';
import type { DesktopDownloads } from '../desktop/desktopBridge';
import { serverVault, type VoraServer } from '../utils/serverVault';
import { getProfileIdFromToken, SessionKeys, StorageKeys } from '../utils/storageKeys';

export const downloadsBridge = (): DesktopDownloads | null => getDesktopBridge()?.downloads ?? null;

export const isOffline = (): boolean => downloadsBridge()?.isOffline === true;

const originOf = (address: string): string | null => {
    try {
        return new URL(address, window.location.origin).origin;
    } catch {
        return null;
    }
};

export const downloadServer = (): VoraServer | undefined => {
    const active = serverVault.getActiveServer();
    const here = (server: VoraServer) => originOf(server.url) === window.location.origin;
    return active && here(active) ? active : serverVault.getServers().find(here);
};

export function isDownloadServer(serverId?: string): boolean {
    const server = downloadServer();
    return server !== undefined && (serverId ?? serverVault.getActiveServerId() ?? server.id) === server.id;
}

export const offlineProfileId = (): string | null => (isOffline() ? sessionStorage.getItem(SessionKeys.offlineProfile) : null);

export const chooseOfflineProfile = (profileId: string | null): void => {
    if (profileId) sessionStorage.setItem(SessionKeys.offlineProfile, profileId);
    else sessionStorage.removeItem(SessionKeys.offlineProfile);
};

export const savedFileAddress = (profileId: string, key: string, name: string, inside = ''): string =>
    `/vora-saved/${profileId}/${key}/${encodeURIComponent(name)}${inside ? `/${inside.split('/').map(encodeURIComponent).join('/')}` : ''}`;

export async function readSaved<T>(profileId: string | null, key: string | null, name: string): Promise<T | null> {
    const text = await downloadsBridge()?.readText(profileId, key, name);
    if (!text) return null;
    try {
        return JSON.parse(text) as T;
    } catch {
        return null;
    }
}

export const writeSaved = async <T>(profileId: string | null, key: string | null, name: string, value: T): Promise<void> => {
    await downloadsBridge()?.writeText(profileId, key, name, JSON.stringify(value));
};

export async function rememberEnteredPin(profileId: string, pin: string): Promise<void> {
    if (!isDownloadServer()) return;
    try {
        await downloadsBridge()?.rememberPin(profileId, pin);
    } catch (error) {
        console.warn('Failed to remember the PIN for offline use', error);
    }
}

export function settleAfterOffline(): void {
    if (isOffline()) return;
    const used = sessionStorage.getItem(SessionKeys.offlineProfile);
    if (!used) return;
    chooseOfflineProfile(null);
    if (getProfileIdFromToken(localStorage.getItem(StorageKeys.profileToken))?.toLowerCase() === used.toLowerCase()) return;
    localStorage.removeItem(StorageKeys.profileToken);
    localStorage.removeItem(StorageKeys.autoLoginProfileId);
}

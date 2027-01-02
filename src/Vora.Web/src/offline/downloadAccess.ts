import type { OpenTime } from '../api/Downloads/downloadService';
import { readSaved, writeSaved } from './offlineMode';

const CHECK_TEXT = 'check.json';
const CLOCK_SLIP_MS = 5 * 60_000;

export interface DownloadAccess {
    checkedAt: number;
    validForSeconds: number | null;
    allowed: boolean;
    blocked: boolean;
    openTimes?: OpenTime[] | null;
}

export const readAccess = (profileId: string): Promise<DownloadAccess | null> => readSaved<DownloadAccess>(profileId, null, CHECK_TEXT);

export const writeAccess = (profileId: string, access: DownloadAccess): Promise<void> => writeSaved(profileId, null, CHECK_TEXT, access);

export const blockAccess = async (profileId: string): Promise<DownloadAccess> => {
    const before = await readAccess(profileId);
    const blocked: DownloadAccess = { checkedAt: before?.checkedAt ?? Date.now(), validForSeconds: before?.validForSeconds ?? null, allowed: before?.allowed ?? false, blocked: true, openTimes: before?.openTimes };
    await writeAccess(profileId, blocked);
    return blocked;
};

export function isLocked(access: DownloadAccess | null, offline: boolean, now = Date.now()): boolean {
    if (!access) return offline;
    if (access.blocked || now < access.checkedAt - CLOCK_SLIP_MS) return true;
    return access.validForSeconds !== null && now > access.checkedAt + access.validForSeconds * 1000;
}

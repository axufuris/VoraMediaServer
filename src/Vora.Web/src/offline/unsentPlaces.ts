import { deviceName, profileIdForServer } from '../api/client';
import { findDownload, getDownloads } from './downloadManager';
import { isDownloadServer } from './offlineMode';
import { noteProgress } from './progressList';

const PLACE_PATH = /^\/(?:books|comics\/issues)\/([0-9a-f-]{36})\/progress$/i;

interface UnsentPlace {
    secondsAgo?: number;
    locator?: string;
    progress?: number;
    positionSeconds?: number;
    pageIndex?: number;
}

export async function keepUnsentPlace(path: string, body: object, serverId?: string): Promise<void> {
    const id = PLACE_PATH.exec(path)?.[1];
    const profileId = profileIdForServer(serverId);
    if (!id || !profileId || !isDownloadServer(serverId) || getDownloads().profileId !== profileId || !findDownload(id)) return;
    const { secondsAgo = 0, locator, progress, positionSeconds, pageIndex } = body as UnsentPlace;
    await noteProgress(profileId, { id, action: 'Place', locator, progress, positionSeconds, pageIndex }, deviceName(), Date.now() - secondsAgo * 1000);
}


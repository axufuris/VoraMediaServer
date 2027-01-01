import { deviceName, profileIdForServer } from '../api/client';
import { kindOf } from './downloadInfo';
import { findDownload, getDownloads } from './downloadManager';
import { takeLeftPlaces } from './leftPlaces';
import { isDownloadServer, isOffline } from './offlineMode';
import { noteProgress } from './progressList';

const PLACE_PATH = /^\/(?:books|comics\/issues|podcasts\/episodes)\/([0-9a-f-]{36})\/(?:progress|state)$/i;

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
    if (!id || !profileId || !isDownloadServer(serverId) || getDownloads().profileId !== profileId) return;
    const title = findDownload(id);
    if (!title) return;
    const { secondsAgo = 0, locator, progress, positionSeconds, pageIndex } = body as UnsentPlace;
    await noteProgress(profileId, { id, kind: kindOf(title.info.type), action: 'Place', locator, progress, positionSeconds, pageIndex }, deviceName(), Date.now() - secondsAgo * 1000);
}

export async function keepLeftPlaces(profileId: string, serverId?: string): Promise<void> {
    if (isOffline() || getDownloads().profileId !== profileId) return;
    for (const { path, body } of takeLeftPlaces(profileId)) await keepUnsentPlace(path, body, serverId);
}

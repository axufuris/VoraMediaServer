import { deviceName, profileIdForServer } from '../api/client';
import { kindOf } from './downloadInfo';
import { findDownload, getDownloads, isOlderThanKept } from './downloadManager';
import { takeLeftPlaces } from './leftPlaces';
import { keepPlace } from './offlineAnswers';
import { isDownloadServer, isOffline } from './offlineMode';
import { noteProgress } from './progressList';

const PLACE_PATH = /^\/(?:books|comics\/issues|podcasts\/episodes)\/([0-9a-f-]{36})\/(?:progress|state)$/i;

interface UnsentPlace {
    secondsAgo?: number;
    locator?: string;
    progress?: number;
    positionSeconds?: number;
    pageIndex?: number;
    isPlayed?: boolean;
}

export async function keepUnsentPlace(path: string, body: object, sentAt: number, serverId?: string): Promise<void> {
    const id = PLACE_PATH.exec(path)?.[1];
    const profileId = profileIdForServer(serverId);
    if (!id || !profileId || !isDownloadServer(serverId) || getDownloads().profileId !== profileId) return;
    const title = findDownload(id);
    if (!title) return;
    const { secondsAgo = 0, locator, progress, positionSeconds, pageIndex, isPlayed } = body as UnsentPlace;
    const at = sentAt - secondsAgo * 1000;
    if (title.state && title.download.state === 'saved' && !getDownloads().isLocked && !isOlderThanKept(id, at)) {
        await keepPlace(profileId, path, { ...body, secondsAgo: Math.max(0, Date.now() - at) / 1000 });
        return;
    }
    const action = isPlayed === undefined ? 'Place' : isPlayed ? 'Finished' : 'Unfinished';
    await noteProgress(profileId, { id, kind: kindOf(title.info.type), action, locator, progress, positionSeconds, pageIndex }, deviceName(), at);
}

export async function keepLeftPlaces(profileId: string, serverId?: string): Promise<void> {
    if (isOffline() || getDownloads().profileId !== profileId) return;
    for (const { path, body } of takeLeftPlaces(profileId)) await keepUnsentPlace(path, body, Date.now(), serverId);
}

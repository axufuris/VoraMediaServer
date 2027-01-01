import { useCallback, useEffect } from 'react';
import { SIGN_IN_LOST } from '../../api/client';
import { useSignalREvent } from '../../hooks/useSignalREvent';
import { askForQueued, blockDownloads, openDownloads, refreshState, refreshWatched, syncDownloads } from '../../offline/downloadManager';
import { downloadsBridge, isDownloadServer } from '../../offline/offlineMode';
export function useDownloadsHost(profileId: string, serverId?: string): void {
    const isHere = profileId !== '' && downloadsBridge() !== null && isDownloadServer(serverId);

    useEffect(() => {
        if (!isHere) return;
        void openDownloads(profileId, serverId)
            .then(async () => (await import('../../offline/unsentPlaces')).keepLeftPlaces(profileId, serverId))
            .then(syncDownloads);
        const onOnline = () => { void syncDownloads(); };
        const onSignInLost = () => { void blockDownloads(); };
        window.addEventListener('online', onOnline);
        window.addEventListener(SIGN_IN_LOST, onSignInLost);
        return () => {
            window.removeEventListener('online', onOnline);
            window.removeEventListener(SIGN_IN_LOST, onSignInLost);
        };
    }, [isHere, profileId, serverId]);

    useSignalREvent('DownloadReady', useCallback(() => { if (isHere) void askForQueued(); }, [isHere]));
    useSignalREvent('UserMediaStateUpdated', useCallback(() => {
        if (isHere) refreshWatched().catch(error => console.warn('Failed to refresh what was watched', error));
    }, [isHere]));
    useSignalREvent<string>('ReadingStateChanged', useCallback((id: string) => {
        if (isHere) refreshState(id).catch(error => console.warn('Failed to refresh the place in a download', error));
    }, [isHere]));
}

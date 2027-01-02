import { useCallback, useMemo } from 'react';
import { useDialog } from '../../dialogs';
import type { DownloadGroupName } from '../../offline/downloadInfo';
import { removeByHand, stopKeepingShow, type DownloadTarget } from '../../offline/downloadManager';
import { nextEpisodes } from '../../offline/nextEpisodes';
import { isDownloadServer, isOffline } from '../../offline/offlineMode';
import { menuAction, type MenuEntry } from '../Client/Primitives/menuEntries';
import { downloadSize } from './downloadLabels';
import { useStartDownload, type DownloadRequest } from './startDownload';
import { useDownloads } from './useDownloads';

export interface DownloadActions {
    remove: (ids: string[], title: string) => Promise<boolean>;
    menuFor: (target: DownloadTarget, from?: string) => MenuEntry[];
    groupMenuFor: (request: DownloadRequest | null) => MenuEntry[];
    keepMenuFor: (show: DownloadGroupName | null) => MenuEntry[];
}

export function useDownloadActions(serverId?: string): DownloadActions {
    const dialog = useDialog();
    const start = useStartDownload();
    const { profileId, titles, queue, keptShows, isAllowed, isLocked } = useDownloads();
    const isHere = profileId !== null && isDownloadServer(serverId);

    const remove = useCallback(async (ids: string[], title: string) => {
        const wanted = titles.filter(({ info }) => ids.includes(info.id));
        const saved = wanted.filter(({ download }) => download.state === 'saved');
        const freed = downloadSize(saved.reduce((sum, { download }) => sum + download.savedBytes, 0));
        const confirmed = saved.length === 0 || await dialog.confirm({
            title: ids.length === 1 ? 'Remove this download?' : `Remove ${ids.length} downloads?`,
            message: ids.length === 1 ? `${title} stays in your library. This frees ${freed}.` : `They stay in your library. This frees ${freed}.`,
            confirmText: 'Remove',
            tone: 'danger',
        });
        if (confirmed) await removeByHand(ids);
        return confirmed;
    }, [dialog, titles]);

    return useMemo<DownloadActions>(() => {
        const canStart = start !== null && isAllowed && !isLocked && !isOffline();
        return {
            remove,
            menuFor: (target, from) => {
                if (!(from ? profileId !== null && isDownloadServer(from) : isHere)) return [];
                const found = titles.find(({ info }) => info.id === target.id);
                if (found || queue.some(queued => queued.id === target.id)) {
                    const label = found?.download.state === 'saved' ? 'Remove download' : 'Cancel download';
                    return [menuAction('remove-download', label, () => { void remove([target.id], target.title); })];
                }
                return canStart ? [menuAction('download', 'Download', () => start({ id: target.id, title: target.title, load: () => Promise.resolve([target]) }))] : [];
            },
            groupMenuFor: request => {
                if (!isHere || !request) return [];
                const { id, title, ids } = request;
                const here = [...titles.map(({ info }) => info), ...queue].filter(each => each.group?.id === id || ids?.includes(each.id)).map(each => each.id);
                const isWhole = ids !== undefined && ids.every(each => here.includes(each));
                return [
                    ...(canStart && !isWhole ? [menuAction('download', 'Download', () => start(request))] : []),
                    ...(here.length > 0 ? [menuAction('remove-download', here.length === 1 ? 'Remove download' : 'Remove downloads', () => { void remove(here, title); })] : []),
                ];
            },
            keepMenuFor: show => {
                if (!isHere || !show) return [];
                const { id, title } = show;
                if (keptShows.some(kept => kept.id === id)) return [menuAction('stop-keeping', 'Stop keeping the next episodes', () => { void stopKeepingShow(id); })];
                return canStart ? [menuAction('keep-next', 'Keep the next 3 episodes', () => start({ id: `next-${id}`, title, keeps: show, load: () => nextEpisodes(id, [], serverId) }))] : [];
            },
        };
    }, [isAllowed, isHere, isLocked, keptShows, profileId, queue, remove, serverId, start, titles]);
}

import { useCallback, useMemo } from 'react';
import { useDialog } from '../../dialogs';
import { removeDownload, type DownloadTarget } from '../../offline/downloadManager';
import { isDownloadServer, isOffline } from '../../offline/offlineMode';
import { menuAction, type MenuEntry } from '../Client/Primitives/menuEntries';
import { downloadSize } from './downloadLabels';
import { useStartDownload } from './startDownload';
import { useDownloads } from './useDownloads';

export interface DownloadActions {
    remove: (ids: string[], title: string) => Promise<boolean>;
    menuFor: (target: DownloadTarget) => MenuEntry[];
}

export function useDownloadActions(serverId?: string): DownloadActions {
    const dialog = useDialog();
    const start = useStartDownload();
    const { profileId, titles, queue, isAllowed, isLocked } = useDownloads();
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
        if (confirmed) for (const id of ids) await removeDownload(id);
        return confirmed;
    }, [dialog, titles]);

    return useMemo<DownloadActions>(() => ({
        remove,
        menuFor: target => {
            if (!isHere) return [];
            const found = titles.find(({ info }) => info.id === target.id);
            if (found || queue.some(queued => queued.id === target.id)) {
                const label = found?.download.state === 'saved' ? 'Remove download' : 'Cancel download';
                return [menuAction('remove-download', label, () => { void remove([target.id], target.title); })];
            }
            return start && isAllowed && !isLocked && !isOffline() ? [menuAction('download', 'Download', () => start(target))] : [];
        },
    }), [isAllowed, isHere, isLocked, queue, remove, start, titles]);
}

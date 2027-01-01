import type { DownloadedTitle, TitleState } from '../../offline/downloadInfo';
import { USUAL_LIMIT_BYTES, type DownloadsState, type QueuedTitle } from '../../offline/downloadManager';
import { formatLength } from '../../utils/bookProgress';

const MIB = 1024 ** 2;
const GIB = 1024 ** 3;
const KEEP_FREE_BYTES = 2 * GIB;

export const LOCKED_LINE = 'Connect to your server to keep using this';
export const STOPPED_LINE = 'The download stopped. Try again.';

export const LIMIT_CHOICES: readonly number[] = [5, 10, 20, 50, 100, 200].map(size => size * GIB);

export function downloadSize(bytes: number): string {
    if (bytes >= GIB) {
        const size = bytes / GIB;
        return `${size.toFixed(1).replace(/\.0$/, '')} GB`;
    }
    return `${Math.max(1, Math.round(bytes / MIB))} MB`;
}

export type StatusTone = 'muted' | 'danger' | 'warning' | 'accent';

export interface DownloadStatus {
    text: string;
    tone: StatusTone;
    percent?: number;
}

const percentOf = ({ savedBytes, totalBytes }: { savedBytes: number; totalBytes: number }): number =>
    totalBytes > 0 ? Math.min(100, Math.floor((savedBytes / totalBytes) * 100)) : 0;

const heldFor: Record<'device-space' | 'limit' | 'connection', string> = {
    'device-space': 'not enough space',
    limit: 'not enough space',
    connection: 'no connection',
};

export function readingLine(type: DownloadedTitle['info']['type'], state: TitleState | null, lengthSeconds: number): string {
    if (!state) return '';
    if (state.isFinished) return 'Finished';
    if (state.progress <= 0) return '';
    if (type === 'Audiobook' && 'positionSeconds' in state) return `${formatLength(Math.max(0, lengthSeconds - state.positionSeconds))} left`;
    return `${Math.max(1, Math.round(state.progress * 100))}% read`;
}

export function statusOf({ download, info, state }: DownloadedTitle, isLocked: boolean): DownloadStatus {
    const percent = percentOf(download);
    switch (download.state) {
        case 'waiting': return { text: 'Waiting', tone: 'muted' };
        case 'saving': return { text: `${percent}% · ${downloadSize(download.savedBytes)} of ${downloadSize(download.totalBytes)}`, tone: 'muted', percent };
        case 'failed': return { text: STOPPED_LINE, tone: 'danger' };
        case 'paused': {
            if (download.hold === 'address') return { text: STOPPED_LINE, tone: 'danger' };
            const why = download.hold && download.hold !== 'person' ? `: ${heldFor[download.hold]}` : '';
            return { text: `Paused${why} · ${percent}%`, tone: 'muted' };
        }
    }
    if (isLocked) return { text: LOCKED_LINE, tone: 'warning' };
    if (info.serverState === 'Newer') return { text: 'A newer file is available', tone: 'accent' };
    if (info.serverState === 'Gone') return { text: 'No longer on your server. Your copy still works.', tone: 'muted' };
    return { text: readingLine(info.type, state, info.lengthSeconds), tone: 'muted' };
}

export const queuedStatus = ({ progress, problem }: QueuedTitle): DownloadStatus =>
    problem !== null
        ? { text: problem || STOPPED_LINE, tone: 'danger' }
        : { text: `Preparing on your server…${progress ? ` ${Math.round(progress)}%` : ''}`, tone: 'muted' };

export const isUnfinished = ({ download }: DownloadedTitle): boolean => download.state !== 'saved';

export const isActive = ({ download }: DownloadedTitle): boolean => download.state === 'waiting' || download.state === 'saving';

export const downloadingCount = ({ titles, queue }: Pick<DownloadsState, 'titles' | 'queue'>): number =>
    titles.filter(isActive).length + queue.filter(queued => queued.problem === null).length;

export interface PageNotice {
    text: string;
    action?: 'retry' | 'change-space';
}

export function pageNotice({ titles, space, isLocked }: Pick<DownloadsState, 'titles' | 'space' | 'isLocked'>, offline: boolean): PageNotice | null {
    if (isLocked && titles.length > 0) return { text: 'Connect to your server to keep using your downloads.', action: 'retry' };
    if (offline) return { text: "You're offline. What you read, watch and listen to is saved here and sent when your server is back.", action: 'retry' };
    const waits = titles.some(isUnfinished);
    if (waits && space && space.freeBytes < KEEP_FREE_BYTES) return { text: 'Downloads are paused. This device has less than 2 GB of free space.' };
    if (titles.some(({ download }) => download.hold === 'device-space')) return { text: 'Downloads are paused. This device has not enough free space for them.' };
    if (titles.some(({ download }) => download.hold === 'limit')) return { text: `Downloads are paused. They would take more than the ${downloadSize(space?.limitBytes ?? USUAL_LIMIT_BYTES)} you set aside.`, action: 'change-space' };
    return null;
}

export interface DownloadGroup {
    id: string;
    title: string | null;
    titles: DownloadedTitle[];
    bytes: number;
}

const sizeOf = (titles: DownloadedTitle[]): number => titles.reduce((sum, { download }) => sum + download.savedBytes, 0);

export function groupsOf(titles: DownloadedTitle[]): DownloadGroup[] {
    const byGroup = new Map<string, DownloadedTitle[]>();
    for (const title of titles) {
        if (isUnfinished(title)) continue;
        const id = title.info.group?.id ?? title.info.id;
        byGroup.set(id, [...byGroup.get(id) ?? [], title]);
    }
    return [...byGroup].map(([id, each]) => ({
        id,
        title: each.length > 1 ? each[0].info.group?.title ?? null : null,
        titles: each,
        bytes: sizeOf(each),
    })).sort((a, b) => b.bytes - a.bytes);
}

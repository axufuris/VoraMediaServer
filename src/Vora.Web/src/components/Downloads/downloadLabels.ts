import type { DownloadSpace } from '../../desktop/desktopBridge';
import { isVideo, type DownloadedTitle, type DownloadType, type TitleState } from '../../offline/downloadInfo';
import { USUAL_LIMIT_BYTES, type DownloadsState, type PreparedTarget, type QueuedTitle } from '../../offline/downloadManager';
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

const NAMES: Record<DownloadType, [one: string, many: string]> = {
    EBook: ['book', 'books'],
    Audiobook: ['book', 'books'],
    Comic: ['issue', 'issues'],
    Track: ['song', 'songs'],
    Podcast: ['episode', 'episodes'],
    Movie: ['movie', 'movies'],
    Episode: ['episode', 'episodes'],
    HomeVideo: ['video', 'videos'],
    Recording: ['recording', 'recordings'],
};

export function countLine(types: DownloadType[]): string {
    const [one, many] = new Set(types).size === 1 ? NAMES[types[0]] : ['title', 'titles'];
    return `${types.length} ${types.length === 1 ? one : many}`;
}

export function sizeLine(chosen: PreparedTarget[], space: DownloadSpace | null): string {
    const known = chosen.filter(({ prepared }) => prepared.totalBytes !== null);
    const bytes = known.reduce((sum, { prepared }) => sum + (prepared.totalBytes ?? 0), 0);
    const isAbout = known.length < chosen.length || known.some(({ prepared }) => prepared.isEstimate);
    const size = known.length === 0 ? 'size unknown' : `${isAbout ? 'about ' : ''}${downloadSize(bytes)}`;
    const count = chosen.length > 1 ? [countLine(chosen.map(({ target }) => target.type))] : [];
    return [...count, count.length > 0 ? size : size[0].toUpperCase() + size.slice(1), ...(space ? [`${downloadSize(space.freeBytes)} free`] : [])].join(' · ');
}

export function freeLine(chosen: PreparedTarget[], space: DownloadSpace | null): string {
    return [...(chosen.length > 1 ? [countLine(chosen.map(({ target }) => target.type))] : []), ...(space ? [`${downloadSize(space.freeBytes)} free`] : [])].join(' · ');
}

export const leftOutLine = (count: number): string => (count === 1 ? "1 of them can't be downloaded." : `${count} of them can't be downloaded.`);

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
    if (state.isFinished) return isVideo(type) ? 'Watched' : 'Finished';
    if (state.progress <= 0) return '';
    if (type !== 'EBook' && 'positionSeconds' in state) return `${formatLength(Math.max(0, lengthSeconds - state.positionSeconds))} left`;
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

export function queuedStatus({ type, progress, problem }: QueuedTitle): DownloadStatus {
    if (problem !== null) return { text: problem || STOPPED_LINE, tone: 'danger' };
    if (progress === null) return { text: isVideo(type) ? 'Waiting for the server' : 'Preparing on your server…', tone: 'muted' };
    const percent = Math.round(progress * 100);
    return { text: `Preparing on your server… ${percent}%`, tone: 'muted', percent };
}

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
        titles: [...each].sort((a, b) => (a.info.place ?? 0) - (b.info.place ?? 0)),
        bytes: sizeOf(each),
    })).sort((a, b) => b.bytes - a.bytes);
}

import type { DownloadKind, DownloadProgress } from '../api/Downloads/downloadService';
import { downloadService } from '../api/Downloads/downloadService';
import { newId } from '../utils/deviceId';
import { readSaved, writeSaved } from './offlineMode';

const LIST_TEXT = 'progress.json';
const AT_ONCE = 500;

export type ProgressNote = Omit<DownloadProgress, 'key' | 'kind' | 'secondsAgo' | 'startedSecondsAgo' | 'deviceName'> & { kind?: DownloadKind; startedAt?: number; changesMark?: boolean };

interface ListedProgress extends ProgressNote {
    key: string;
    at: number;
    deviceName: string;
}

const secondsSince = (at: number): number => Math.max(0, Math.round((Date.now() - at) / 1000));

let turn: Promise<void> = Promise.resolve();

function inTurn<T>(work: () => Promise<T>): Promise<T> {
    const result = turn.then(work);
    turn = result.then(() => undefined, () => undefined);
    return result;
}

const read = async (profileId: string): Promise<ListedProgress[]> => (await readSaved<ListedProgress[]>(profileId, null, LIST_TEXT)) ?? [];

const write = (profileId: string, list: ListedProgress[]): Promise<void> => writeSaved(profileId, null, LIST_TEXT, list);

function withoutOlderPlace(list: ListedProgress[], id: string): ListedProgress[] {
    const last = list.findLastIndex(entry => entry.id === id && ['Place', 'Finished', 'Unfinished'].includes(entry.action));
    return last >= 0 && list[last].action === 'Place' && !list[last].changesMark ? list.filter((_, index) => index !== last) : list;
}

export const noteProgress = (profileId: string, note: ProgressNote, deviceName: string, at = Date.now()): Promise<string> => inTurn(async () => {
    const key = newId();
    const list = await read(profileId);
    const earlier = list.filter(entry => entry.at <= at);
    const later = list.filter(entry => entry.at > at);
    await write(profileId, [...(note.action === 'Place' ? withoutOlderPlace(earlier, note.id) : earlier), { ...note, key, at, deviceName }, ...later]);
    return key;
});

export const changeNoted = (profileId: string, key: string, change: Partial<ProgressNote & { at: number }> | null): Promise<void> => inTurn(async () => {
    const list = await read(profileId);
    await write(profileId, change ? list.map(entry => (entry.key === key ? { ...entry, ...change } : entry)) : list.filter(entry => entry.key !== key));
});

export const hasProgressToSend = (profileId: string): Promise<boolean> => inTurn(async () => (await read(profileId)).length > 0);

export async function sendProgressList(profileId: string, serverId?: string): Promise<void> {
    for (;;) {
        const list = await inTurn(() => read(profileId));
        if (list.length === 0) return;
        const sent = [...list].sort((a, b) => a.at - b.at).slice(0, AT_ONCE);
        const results = await downloadService.sendProgress(profileId, sent.map(({ at, startedAt, ...entry }) => ({
            ...entry,
            changesMark: undefined,
            kind: entry.kind ?? 'Media',
            secondsAgo: secondsSince(at),
            ...(startedAt === undefined ? {} : { startedSecondsAgo: secondsSince(startedAt) }),
        })), serverId);
        const done = new Set(results.map(result => result.key));
        if (!sent.some(entry => done.has(entry.key))) return;
        await inTurn(async () => write(profileId, (await read(profileId)).filter(entry => !done.has(entry.key))));
    }
}

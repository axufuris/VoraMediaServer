import { AxiosError } from 'axios';
import { deviceName } from '../api/client';
import { kindOf, type DownloadedTitle, type TitleState } from './downloadInfo';
import { rememberState } from './downloadManager';
import { savedFileAddress } from './offlineMode';
import { noteProgress, type ProgressNote } from './progressList';
import { afterFinished, afterUnfinished } from './readingRules';

const NEEDS_SERVER = 'This needs your server, and you are offline.';

export interface OfflineRequest {
    method: string;
    path: string;
    params?: Record<string, string | number | boolean | undefined>;
    body?: object;
}

export type Answer = object | string | null;

export interface AskedTitle {
    profileId: string;
    title: DownloadedTitle;
    request: OfflineRequest;
    rest: string;
}

export const notHere = (): never => { throw new AxiosError(NEEDS_SERVER, AxiosError.ERR_NETWORK); };

export const fileOf = ({ profileId, title }: Pick<AskedTitle, 'profileId' | 'title'>, name: string, inside?: string): string =>
    savedFileAddress(profileId, title.download.key, name, inside);

export const coverOf = (asked: Pick<AskedTitle, 'profileId' | 'title'>): string | null =>
    asked.title.info.coverName ? fileOf(asked, asked.title.info.coverName) : null;

const happenedAt = ({ body }: OfflineRequest): number => Date.now() - ((body as { secondsAgo?: number } | undefined)?.secondsAgo ?? 0) * 1000;

export const stampOf = (asked: AskedTitle): string => new Date(happenedAt(asked.request)).toISOString();

export async function note(asked: AskedTitle, entry: Omit<ProgressNote, 'id'>, next: TitleState | null): Promise<Answer> {
    if (!next) return asked.title.state;
    const changesMark = next.isFinished !== asked.title.state?.isFinished;
    await noteProgress(asked.profileId, { ...entry, changesMark, id: asked.title.info.id, kind: kindOf(asked.title.info.type) }, deviceName(), happenedAt(asked.request));
    await rememberState(asked.title.info.id, next);
    return next;
}

export const soundOf = (asked: AskedTitle): string => (asked.title.info.parts.length > 0 ? fileOf(asked, asked.title.info.parts[0].name) : notHere());

export const nowStamp = (): string => new Date().toISOString();

export const markFinished = (asked: AskedTitle): Promise<Answer> =>
    note(asked, { action: 'Finished' }, asked.title.state ? afterFinished(asked.title.state, stampOf(asked)) : notHere());

export const markUnfinished = (asked: AskedTitle): Promise<Answer> =>
    note(asked, { action: 'Unfinished' }, asked.title.state ? afterUnfinished(asked.title.state) : notHere());

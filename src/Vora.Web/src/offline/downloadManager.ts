import { annotationService } from '../api/Books/annotationService';
import { bookService } from '../api/Books/bookService';
import { getResponseStatus, isMissingProfile, isOutsideHours } from '../api/client';
import { comicService } from '../api/Comics/comicService';
import { profileService } from '../api/Users/profileService';
import { podcastService } from '../api/Podcasts/podcastService';
import { downloadService, type DownloadCheck, type DownloadQuality, type PreparedDownload, type PreparedFile } from '../api/Downloads/downloadService';
import { onSavedPlace } from '../components/Books/savedPlace';
import { onSavedComic } from '../components/Comics/savedPlace';
import type { DownloadFile, DownloadSpace, SavedDownload } from '../desktop/desktopBridge';
import { thumbUrl } from '../utils/thumbnails';
import { serverTimeMs } from '../utils/serverTime';
import { blockAccess, isLocked, readAccess, writeAccess, type DownloadAccess } from './downloadAccess';
import {
    ANNOTATIONS_TEXT, BOOKMARKS_TEXT, describeTitle, DETAILS_TEXT, downloadKey, episodeState, isComicState, isEpisodeState, kindOf, parseInfo, STATE_TEXT,
    isVideo, isWatched, PREFERENCES_TEXT,
    type CommercialBreak, type DownloadedTitle, type DownloadGroupName, type DownloadInfo, type DownloadType, type TitleDetails, type TitleState, type TitleTexts,
} from './downloadInfo';
import { downloadsBridge, isOffline, readSaved, writeSaved } from './offlineMode';
import { forgetLeftPlaces } from './leftPlaces';
import { hasProgressToSend, sendProgressList } from './progressList';
import { rememberProfiles, removeOtherAccounts } from './savedProfiles';
import { nextEpisodes, type KeptShow } from './nextEpisodes';
import { describeRecording, readVideoTexts, savesSubtitle, watchedStates } from './videoDownload';

const QUEUE_TEXT = 'queue.json';
const SETTINGS_TEXT = 'settings.json';
const KEPT_SHOWS_TEXT = 'kept-shows.json';
const DEVICE_TEXT = 'device.json';
const CHECK_AT_ONCE = 1000;
const PREPARE_AT_ONCE = 50;
const USUAL_WAIT_SECONDS = 15;
const LEAVE_OPEN_TITLE_MS = 5 * 60_000;
const RENEW_AGAIN_AFTER_MS = 60_000;
const EPISODES_TO_REFRESH = 500;
const LOCK_CHECK_MS = 60_000;
const DAY_MS = 24 * 60 * 60_000;
const GIB = 1024 ** 3;
export const USUAL_LIMIT_BYTES = 20 * GIB;

export interface DownloadTarget {
    id: string;
    type: DownloadType;
    title: string;
    line?: string;
    coverUrl?: string | null;
    group?: DownloadGroupName | null;
    place?: number | null;
    lengthSeconds?: number;
    feedId?: string;
    quality?: DownloadQuality;
    keptFor?: string;
    commercials?: CommercialBreak[];
    positionSeconds?: number;
    isPlayed?: boolean;
}

export interface PreparedTarget {
    target: DownloadTarget;
    prepared: PreparedDownload;
}

export interface QueuedTitle extends DownloadTarget {
    progress: number | null;
    problem: string | null;
}

interface SavedSettings {
    removesWhenFinished: boolean;
}

export interface DownloadsState {
    profileId: string | null;
    isLoaded: boolean;
    titles: DownloadedTitle[];
    queue: QueuedTitle[];
    keptShows: KeptShow[];
    space: DownloadSpace | null;
    isAllowed: boolean;
    isLocked: boolean;
    notice: string | null;
    removesWhenFinished: boolean;
}

const nothing: DownloadsState = { profileId: null, isLoaded: false, titles: [], queue: [], keptShows: [], space: null, isAllowed: false, isLocked: false, notice: null, removesWhenFinished: false };

let state = nothing;
let access: DownloadAccess | null = null;
let hasSettings = false;
let server: string | undefined;
let opening: Promise<void> | null = null;
let syncing: Promise<void> | null = null;
let pollTimer = 0;
let dayTimer = 0;
let lockTimer = 0;
let stopListening: (() => void)[] = [];
const renewed = new Map<string, number>();
const listeners = new Set<() => void>();

const update = (patch: Partial<DownloadsState>): void => {
    state = { ...state, ...patch };
    for (const listener of listeners) listener();
};

export const getDownloads = (): DownloadsState => state;

export const subscribeDownloads = (listener: () => void): (() => void) => {
    listeners.add(listener);
    return () => { listeners.delete(listener); };
};

export const findDownload = (id: string): DownloadedTitle | undefined => {
    const key = downloadKey(id);
    return state.titles.find(title => title.download.key === key);
};

export const isQueued = (id: string): boolean => state.queue.some(queued => queued.id.toLowerCase() === id.toLowerCase());

const withTitle = (titles: DownloadedTitle[], title: DownloadedTitle): DownloadedTitle[] =>
    titles.some(each => each.download.key === title.download.key)
        ? titles.map(each => (each.download.key === title.download.key ? title : each))
        : [...titles, title];

const without = (key: string): DownloadedTitle[] => state.titles.filter(title => title.download.key !== key);

async function refreshSpace(): Promise<void> {
    const { profileId } = state;
    const space = profileId ? await downloadsBridge()?.space(profileId) : null;
    if (space && state.profileId === profileId) update({ space });
}

function onDownloadChanged(download: SavedDownload): void {
    const info = parseInfo(download);
    if (!info || download.profileId !== state.profileId) return;
    const before = state.titles.find(title => title.download.key === download.key);
    update({ titles: withTitle(state.titles, { download, info, state: before?.state ?? null }) });
    if (before?.download.state !== download.state) void refreshSpace();
    if (download.hold === 'address' && !isOffline()) void renew(info).catch(failure => console.warn('Failed to go on with a download', failure));
}

const applyAccess = (next: DownloadAccess | null): void => {
    access = next;
    update({ isAllowed: next?.allowed ?? false, isLocked: isLocked(next, isOffline()) });
};

const saveQueue = async (queue: QueuedTitle[]): Promise<void> => {
    update({ queue });
    if (state.profileId) await writeSaved(state.profileId, null, QUEUE_TEXT, queue);
};

export function openDownloads(profileId: string, serverId?: string): Promise<void> {
    server = serverId;
    if (state.profileId === profileId && opening) return opening;
    closeDownloads();
    update({ ...nothing, profileId });
    opening = load(profileId).catch(failure => {
        console.error('Failed to read the downloads', failure);
        opening = null;
    });
    return opening;
}

export function closeDownloads(): void {
    window.clearTimeout(pollTimer);
    window.clearInterval(dayTimer);
    window.clearInterval(lockTimer);
    for (const stop of stopListening) stop();
    stopListening = [];
    opening = null;
    access = null;
    state = nothing;
}

async function load(profileId: string): Promise<void> {
    const bridge = downloadsBridge();
    if (!bridge) return;
    window.addEventListener('podcast:episode-state-changed', onEpisodeChanged);
    stopListening = [
        bridge.onChange(change => {
            if (change.type === 'changed') onDownloadChanged(change.download);
            else if (change.profileId === state.profileId) {
                update({ titles: without(change.key) });
                void refreshSpace();
            }
        }),
        onSavedPlace(({ state: saved }) => { void rememberNewer(saved.bookId, saved); }),
        () => window.removeEventListener('podcast:episode-state-changed', onEpisodeChanged),
        onSavedComic(saved => { void rememberNewer(saved.issueId, saved); }),
    ];
    const [downloads, queue, keptShows, settings, space, known] = await Promise.all([
        bridge.list(profileId),
        readSaved<QueuedTitle[]>(profileId, null, QUEUE_TEXT),
        readSaved<KeptShow[]>(profileId, null, KEPT_SHOWS_TEXT),
        readSaved<SavedSettings>(profileId, null, SETTINGS_TEXT),
        bridge.space(profileId),
        readAccess(profileId),
    ]);
    const titles = await Promise.all(downloads.map(async download => {
        const info = parseInfo(download);
        return info && { download, info, state: await readSaved<TitleState>(profileId, download.key, STATE_TEXT) };
    }));
    if (state.profileId !== profileId) return;
    hasSettings = settings !== null;
    update({
        titles: titles.filter(title => title !== null),
        queue: queue ?? [],
        keptShows: keptShows ?? [],
        space,
        removesWhenFinished: settings?.removesWhenFinished ?? false,
        isLoaded: true,
    });
    applyAccess(known);
    lockTimer = window.setInterval(() => {
        const locked = isLocked(access, isOffline());
        if (locked !== state.isLocked) update({ isLocked: locked });
    }, LOCK_CHECK_MS);
    if (!isOffline()) dayTimer = window.setInterval(() => { void syncDownloads(); }, DAY_MS);
    await removeFinished();
}

export async function rememberState(id: string, next: TitleState): Promise<void> {
    const title = findDownload(id);
    if (!title || !state.profileId) return;
    update({ titles: withTitle(state.titles, { ...title, state: next }) });
    await writeSaved(state.profileId, title.download.key, STATE_TEXT, next);
}

const lastUsed = (title: TitleState): number => serverTimeMs(isComicState(title) ? title.lastReadAt : title.lastListenedAt);

export function isOlderThanKept(id: string, at: number): boolean {
    const kept = findDownload(id)?.state;
    return kept ? at < lastUsed(kept) : false;
}

async function rememberNewer(id: string, next: TitleState): Promise<void> {
    if (!isOlderThanKept(id, lastUsed(next))) await rememberState(id, next);
}

async function serverState(info: Pick<DownloadInfo, 'id' | 'type'>): Promise<TitleState | null> {
    if (info.type === 'Comic') return comicService.getState(info.id, server);
    return info.type === 'EBook' || info.type === 'Audiobook' ? bookService.getState(info.id, server) : null;
}

async function rememberEpisode(id: string, positionSeconds: number, isPlayed: boolean, at: string | null): Promise<void> {
    const title = findDownload(id);
    if (title?.info.type !== 'Podcast') return;
    const before = title.state && isEpisodeState(title.state) ? title.state : null;
    await rememberState(id, episodeState(id, positionSeconds, isPlayed, title.info.lengthSeconds, before, at));
}

const onEpisodeChanged = (event: Event): void => {
    const { episodeId, positionSeconds, isPlayed } = (event as CustomEvent<{ episodeId: string; positionSeconds: number; isPlayed: boolean }>).detail;
    if (!isOffline()) void rememberEpisode(episodeId, positionSeconds, isPlayed, new Date().toISOString());
};

async function refreshEpisodes(): Promise<void> {
    if (!state.profileId || await hasProgressToSend(state.profileId)) return;
    const feeds = new Set(state.titles.flatMap(({ info }) => info.feedId ?? []));
    for (const feedId of feeds) {
        const episodes = await podcastService.getEpisodes(feedId, EPISODES_TO_REFRESH, server);
        for (const { id, positionSeconds, isPlayed } of episodes) await rememberEpisode(id, positionSeconds, isPlayed, null);
    }
}

export async function refreshWatched(): Promise<void> {
    if (!state.profileId || isOffline() || await hasProgressToSend(state.profileId)) return;
    const videos = state.titles.filter(({ info }) => isWatched(info.type));
    let hasFinished = false;
    for (const [id, next] of await watchedStates(videos, server)) {
        const isNew = next.isFinished && findDownload(id)?.state?.isFinished === false;
        hasFinished ||= isNew;
        await rememberState(id, isNew && isEpisodeState(next) ? { ...next, lastListenedAt: new Date().toISOString() } : next);
    }
    if (hasFinished) await keepNextEpisodes();
}

const saveKeptShows = async (keptShows: KeptShow[]): Promise<void> => {
    update({ keptShows });
    if (state.profileId) await writeSaved(state.profileId, null, KEPT_SHOWS_TEXT, keptShows);
};

export const keepShow = (show: DownloadGroupName, quality: DownloadQuality): Promise<void> =>
    saveKeptShows([...state.keptShows.filter(({ id }) => id !== show.id), { ...show, quality, leftOut: [] }]);

export const stopKeepingShow = (showId: string): Promise<void> => saveKeptShows(state.keptShows.filter(({ id }) => id !== showId));

const hasId = (ids: string[], id: string): boolean => ids.some(each => each.toLowerCase() === id.toLowerCase());

export async function removeByHand(ids: string[]): Promise<void> {
    const keptFor = [...state.titles.map(({ info }) => info), ...state.queue].filter(({ id, keptFor }) => keptFor && hasId(ids, id));
    if (keptFor.length > 0) {
        await saveKeptShows(state.keptShows.map(show => ({ ...show, leftOut: [...show.leftOut, ...keptFor.filter(each => each.keptFor === show.id).map(({ id }) => id)] })));
    }
    for (const id of ids) await removeDownload(id);
}

async function keepNextOf({ id: showId, quality, leftOut }: KeptShow): Promise<void> {
    const { profileId } = state;
    const next = await nextEpisodes(showId, leftOut, server);
    const wanted = next.filter(({ id }) => !findDownload(id) && !isQueued(id)).map(target => ({ ...target, quality }));
    if (wanted.length > 0) {
        const prepared = await prepareDownloads(wanted);
        if (state.profileId !== profileId || !state.keptShows.some(({ id }) => id === showId)) return;
        await startDownloads(prepared);
    }
    const watched = state.titles.filter(({ info, state: watching }) =>
        info.keptFor === showId && watching?.isFinished && !next.some(({ id }) => id === info.id) && Date.now() - lastUsed(watching) > LEAVE_OPEN_TITLE_MS);
    for (const { info } of watched) await removeDownload(info.id);
}

let keeping: Promise<void> = Promise.resolve();

export function keepNextEpisodes(): Promise<void> {
    keeping = keeping.then(async () => {
        if (isOffline() || !state.isAllowed || state.isLocked) return;
        for (const show of state.keptShows) {
            try {
                await keepNextOf(show);
            } catch (failure) {
                if (getResponseStatus(failure) === 404) await stopKeepingShow(show.id);
                else console.warn('Failed to keep the next episodes of a show', failure);
            }
        }
    });
    return keeping;
}

export async function refreshState(id: string): Promise<void> {
    const title = findDownload(id);
    if (!title || !state.profileId || isOffline() || await hasProgressToSend(state.profileId)) return;
    const next = await serverState(title.info);
    if (next) await rememberState(id, next);
}

export async function removeFinished(): Promise<void> {
    if (!state.removesWhenFinished || state.isLocked) return;
    const done = state.titles.filter(({ info, state: reading }) =>
        reading !== null && reading.isFinished && reading.timesFinished > info.timesFinished && Date.now() - lastUsed(reading) > LEAVE_OPEN_TITLE_MS);
    for (const { info } of done) await removeDownload(info.id);
}

export async function prepareDownloads<T extends Pick<DownloadTarget, 'id' | 'type' | 'quality'>>(targets: T[], onlyChoices = false): Promise<{ target: T; prepared: PreparedDownload }[]> {
    const answers: { target: T; prepared: PreparedDownload }[] = [];
    for (let at = 0; at < targets.length; at += PREPARE_AT_ONCE) {
        const asked = targets.slice(at, at + PREPARE_AT_ONCE);
        const prepared = await downloadService.prepare(state.profileId ?? '', asked.map(({ id, type, quality }) => ({ kind: kindOf(type), id, quality: quality ?? 'Original' })), server, onlyChoices);
        const byId = new Map(prepared.map(answer => [answer.id.toLowerCase(), answer]));
        for (const target of asked) {
            const answer = byId.get(target.id.toLowerCase());
            if (answer) answers.push({ target, prepared: answer });
        }
    }
    return answers;
}

export async function startDownloads(chosen: PreparedTarget[]): Promise<void> {
    if (!hasSettings) await setDownloadLimit(USUAL_LIMIT_BYTES);
    const waiting = chosen.filter(({ prepared }) => prepared.status === 'Preparing');
    if (waiting.length > 0) {
        const ids = new Set(waiting.map(({ target }) => target.id));
        await saveQueue([...state.queue.filter(queued => !ids.has(queued.id)), ...waiting.map(({ target, prepared }) => ({ ...target, progress: prepared.progress, problem: null }))]);
        pollAfter(Math.min(...waiting.map(({ prepared }) => prepared.retryAfterSeconds ?? USUAL_WAIT_SECONDS)));
    }
    let saved = false;
    for (const { target, prepared } of chosen) {
        if (prepared.status !== 'Ready') continue;
        await saveTitle(target, prepared);
        saved = true;
    }
    if (saved) afterSaving();
}

export const startDownload = (target: DownloadTarget, prepared: PreparedDownload): Promise<void> => startDownloads([{ target, prepared }]);

function afterSaving(): void {
    const { profileId } = state;
    void refreshSpace();
    if (profileId) void keepForOffline().catch(failure => console.warn('Failed to keep the app for offline use', failure));
}

function pollAfter(seconds: number): void {
    window.clearTimeout(pollTimer);
    pollTimer = window.setTimeout(() => { void askForQueued(); }, Math.max(1, seconds) * 1000);
}

export async function askForQueued(): Promise<void> {
    window.clearTimeout(pollTimer);
    const waiting = state.queue.filter(queued => queued.problem === null);
    if (isOffline() || waiting.length === 0) return;
    let wait = USUAL_WAIT_SECONDS;
    try {
        for (const { target, prepared } of await prepareDownloads(waiting)) {
            const queued = state.queue.find(each => each.id === target.id);
            if (!queued) continue;
            if (prepared.status === 'Preparing') {
                wait = prepared.retryAfterSeconds ?? wait;
                update({ queue: state.queue.map(each => (each === queued ? { ...each, progress: prepared.progress } : each)) });
            } else if (prepared.status === 'NotPossible') {
                await saveQueue(state.queue.map(each => (each === queued ? { ...each, problem: prepared.problem ?? '' } : each)));
            } else {
                if (prepared.status === 'Ready') {
                    await saveTitle(queued, prepared);
                    afterSaving();
                }
                await saveQueue(state.queue.filter(each => each.id !== queued.id));
            }
        }
    } catch (failure) {
        console.warn('Failed to ask for the files of a download', failure);
    }
    if (state.queue.some(queued => queued.problem === null)) pollAfter(wait);
}

const addressOf = (file: PreparedFile): string =>
    /^http:\/\//i.test(file.url) && (file.role === 'Cover' || file.role === 'Backdrop') ? thumbUrl(file.url, file.role === 'Cover' ? 500 : 1920, 'poster') ?? file.url : file.url;

const endingOf = (file: PreparedFile): string => /\.([a-z0-9]{2,4})$/i.exec(file.name)?.[1].toLowerCase() ?? 'mp3';

interface NamedFile {
    file: PreparedFile;
    name: string;
}

function nameFiles(files: PreparedFile[], withCover: boolean): NamedFile[] {
    const parts = files.filter(file => file.role === 'Audio').sort((a, b) => (a.partIndex ?? 0) - (b.partIndex ?? 0));
    const packaged = files.find(file => file.role === 'Package');
    const video = files.find(file => file.role === 'Video');
    const picture = (role: 'Cover' | 'Backdrop', name: string): NamedFile[] => {
        const found = withCover ? files.find(file => file.role === role) : undefined;
        return found ? [{ file: found, name }] : [];
    };
    return [
        ...(packaged ? [{ file: packaged, name: 'package.zip' }] : []),
        ...parts.map((file, index) => ({ file, name: `part-${index + 1}.${endingOf(file)}` })),
        ...(video ? [{ file: video, name: `video.${endingOf(video)}` }] : []),
        ...files.filter(savesSubtitle).map(file => ({ file, name: file.name.toLowerCase() })),
        ...picture('Cover', 'cover'),
        ...picture('Backdrop', 'backdrop'),
    ];
}

const toBridgeFile = ({ file, name }: NamedFile): DownloadFile => ({ name, url: addressOf(file), sizeBytes: file.sizeBytes, contentType: file.contentType });

async function readTexts(target: DownloadTarget, prepared: PreparedDownload): Promise<TitleTexts> {
    const { id, type } = target;
    if (type === 'Recording') return describeRecording(target);
    if (isVideo(type)) return readVideoTexts(target, prepared, findDownload(id)?.state ?? null, server);
    if (type === 'Track' || type === 'Podcast') {
        const lengthSeconds = target.lengthSeconds ?? 0;
        const reading = type === 'Podcast' ? findDownload(id)?.state ?? episodeState(id, target.positionSeconds ?? 0, target.isPlayed ?? false, lengthSeconds) : null;
        return {
            description: {
                id, type, title: target.title, line: target.line ?? '', group: target.group ?? null, place: target.place ?? null, feedId: target.feedId,
                coverUrl: target.coverUrl ?? null, lengthSeconds, timesFinished: reading?.timesFinished ?? 0,
            },
            state: reading,
            texts: [],
        };
    }
    const details: TitleDetails = type === 'Comic' ? await comicService.getIssue(id, server) : await bookService.getBook(id, server);
    const marks = type === 'Audiobook' ? await bookService.getBookmarks(id, server) : type === 'EBook' ? await annotationService.list(id, server) : null;
    return {
        description: describeTitle(details),
        state: details.state,
        texts: [[DETAILS_TEXT, details], ...(marks ? [[type === 'Audiobook' ? BOOKMARKS_TEXT : ANNOTATIONS_TEXT, marks] satisfies [string, object]] : [])],
    };
}

async function saveTitle(target: DownloadTarget, prepared: PreparedDownload, withCover = true): Promise<void> {
    const bridge = downloadsBridge();
    const { profileId } = state;
    if (!bridge || !profileId) return;
    const { id } = target;
    const { description, state: reading, texts } = await readTexts(target, prepared);
    const named = nameFiles(prepared.files, withCover);
    const info: DownloadInfo = {
        ...description,
        version: prepared.version,
        serverState: 'Ok',
        quality: target.quality,
        keptFor: target.keptFor,
        coverName: named.find(each => each.file.role === 'Cover')?.name ?? null,
        backdropName: named.find(each => each.file.role === 'Backdrop')?.name ?? null,
        packageName: named.find(each => each.file.role === 'Package')?.name ?? null,
        parts: named.filter(each => each.file.role === 'Audio' || each.file.role === 'Video').map(({ file, name }) => ({ name, startSeconds: file.startSeconds ?? 0, durationSeconds: file.durationSeconds ?? 0 })),
    };
    const key = downloadKey(id);
    const download = await bridge.save(profileId, key, JSON.stringify(info), named.map(toBridgeFile));
    for (const [name, value] of texts) await writeSaved(profileId, key, name, value);
    if (reading) await writeSaved(profileId, key, STATE_TEXT, reading);
    if (state.profileId !== profileId) return;
    const latest = findDownload(id)?.download ?? download;
    update({ titles: withTitle(state.titles, { download: latest, info, state: reading }) });
}

const targetOf = ({ id, type, title, line, coverUrl, group, place, lengthSeconds, feedId, quality, keptFor, commercials }: DownloadInfo): DownloadTarget =>
    ({ id, type, title, line, coverUrl, group, place, lengthSeconds, feedId, quality, keptFor, commercials });

async function renew(info: DownloadInfo, asked = false): Promise<void> {
    const last = renewed.get(info.id) ?? 0;
    const again = !asked && Date.now() - last < RENEW_AGAIN_AFTER_MS;
    if (again && !info.coverName) return;
    renewed.set(info.id, Date.now());
    const [answer] = await prepareDownloads([info]);
    if (answer?.prepared.status === 'Ready') {
        await saveTitle(info, answer.prepared, !again);
        afterSaving();
    } else if (answer?.prepared.status === 'Preparing') await startDownload(targetOf(info), answer.prepared);
}

export async function keepDownloading(id: string): Promise<void> {
    const queued = state.queue.find(each => each.id === id);
    if (queued) {
        await saveQueue(state.queue.map(each => (each.id === id ? { ...each, problem: null } : each)));
        await askForQueued();
        return;
    }
    const title = findDownload(id);
    if (!title || !state.profileId) return;
    if (!isOffline() && (title.download.state === 'failed' || title.download.hold === 'address')) await renew(title.info, true);
    else await downloadsBridge()?.resume(state.profileId, title.download.key);
}

export const getNewerFile = async (id: string): Promise<void> => {
    const title = findDownload(id);
    if (title) await renew(title.info, true);
};

export const pauseDownload = async (id: string): Promise<void> => {
    if (state.profileId) await downloadsBridge()?.pause(state.profileId, downloadKey(id));
};

export async function removeDownload(id: string): Promise<void> {
    const { profileId } = state;
    if (!profileId) return;
    if (state.queue.some(queued => queued.id === id)) await saveQueue(state.queue.filter(queued => queued.id !== id));
    if (!findDownload(id)) return;
    await downloadsBridge()?.remove(profileId, downloadKey(id));
    update({ titles: without(downloadKey(id)) });
}

export async function removeEveryDownload(): Promise<void> {
    await saveKeptShows([]);
    await saveQueue([]);
    for (const { info } of [...state.titles]) await removeDownload(info.id);
}

export async function setDownloadLimit(limitBytes: number | null): Promise<void> {
    const space = state.profileId ? await downloadsBridge()?.setLimit(state.profileId, limitBytes) : null;
    if (!hasSettings) await saveSettings(state.removesWhenFinished);
    if (space) update({ space });
}

async function saveSettings(removesWhenFinished: boolean): Promise<void> {
    hasSettings = true;
    if (state.profileId) await writeSaved<SavedSettings>(state.profileId, null, SETTINGS_TEXT, { removesWhenFinished });
}

export async function setRemovesWhenFinished(removesWhenFinished: boolean): Promise<void> {
    update({ removesWhenFinished });
    await saveSettings(removesWhenFinished);
    await removeFinished();
}

export const clearDownloadNotice = (): void => update({ notice: null });

export async function blockDownloads(): Promise<void> {
    const { profileId } = state;
    if (!profileId) return;
    for (const id of await downloadsBridge()?.profiles() ?? []) {
        const blocked = await blockAccess(id);
        if (id.toLowerCase() === profileId.toLowerCase()) applyAccess(blocked);
    }
}

export function syncDownloads(): Promise<void> {
    if (!downloadsBridge() || isOffline()) return Promise.resolve();
    syncing ??= sync()
        .catch(failure => console.warn('Failed to check the downloads', failure))
        .finally(() => { syncing = null; });
    return syncing;
}

async function checkWithServer(profileId: string, deviceKey: string | null): Promise<DownloadCheck> {
    const items = state.titles.map(({ info }) => ({ kind: kindOf(info.type), id: info.id, version: info.version }));
    let answer = await downloadService.check(profileId, deviceKey, items.slice(0, CHECK_AT_ONCE), server);
    for (let at = CHECK_AT_ONCE; at < items.length && answer.allowed && !answer.removeAll; at += CHECK_AT_ONCE) {
        const next = await downloadService.check(profileId, answer.deviceKey ?? deviceKey, items.slice(at, at + CHECK_AT_ONCE), server);
        answer = { ...next, items: [...answer.items, ...next.items] };
    }
    return answer;
}

const removedLine = (count: number): string =>
    count === 1 ? '1 download was removed, because this profile may no longer keep it.' : `${count} downloads were removed, because this profile may no longer keep them.`;

async function applyCheck(profileId: string, answer: DownloadCheck, deviceKey: string | null): Promise<void> {
    const bridge = downloadsBridge();
    if (!bridge) return;
    if (answer.removeAll) {
        const had = state.titles.length > 0 || state.queue.length > 0;
        await bridge.removeAll();
        update({ titles: [], queue: [], keptShows: [], ...(had ? { notice: 'An admin removed the downloads on this device.' } : {}) });
    } else if (!answer.allowed) {
        const count = state.titles.length;
        await removeEveryDownload();
        if (count > 0) update({ notice: removedLine(count) });
    } else {
        const refused = answer.items.filter(item => item.state === 'NotAllowed' && findDownload(item.id));
        for (const item of refused) {
            const title = findDownload(item.id);
            if (title) await removeDownload(title.info.id);
        }
        if (refused.length > 0) update({ notice: removedLine(refused.length) });
        for (const item of answer.items) {
            const title = findDownload(item.id);
            if (!title || item.state === 'NotAllowed' || title.info.serverState === item.state) continue;
            await bridge.setInfo(profileId, title.download.key, JSON.stringify({ ...title.info, serverState: item.state }));
        }
    }
    if (answer.deviceKey && answer.deviceKey !== deviceKey) await writeSaved(null, null, DEVICE_TEXT, { deviceKey: answer.deviceKey });
    const next: DownloadAccess = { checkedAt: Date.now(), validForSeconds: answer.validForSeconds, allowed: answer.allowed, blocked: false, openTimes: answer.openTimes };
    await writeAccess(profileId, next);
    applyAccess(next);
}

async function sync(): Promise<void> {
    await opening;
    const { profileId } = state;
    if (!profileId) return;
    await removeOtherAccounts(server);
    await sendProgressList(profileId, server).catch(failure => console.warn('Failed to send what was read offline', failure));
    const deviceKey = (await readSaved<{ deviceKey: string }>(null, null, DEVICE_TEXT))?.deviceKey ?? null;
    let answer: DownloadCheck;
    try {
        answer = await checkWithServer(profileId, deviceKey);
    } catch (failure) {
        if (isOutsideHours(failure) || isMissingProfile(failure)) return;
        if (getResponseStatus(failure) === 403) applyAccess(await blockAccess(profileId));
        else if (getResponseStatus(failure) === 404) update({ isAllowed: false });
        else throw failure;
        return;
    }
    if (state.profileId !== profileId) return;
    await applyCheck(profileId, answer, deviceKey);
    if (state.titles.length > 0) await keepForOffline();
    for (const { info } of [...state.titles]) await refreshState(info.id).catch(failure => console.warn('Failed to refresh the place in a download', failure));
    await refreshWatched().catch(failure => console.warn('Failed to refresh what was watched', failure));
    await refreshEpisodes().catch(failure => console.warn('Failed to refresh the places in podcasts', failure));
    await removeFinished();
    await keepNextEpisodes();
    for (const { info, download } of state.titles) {
        if (download.hold === 'address') await renew(info).catch(failure => console.warn('Failed to go on with a download', failure));
    }
    await askForQueued();
}

async function rememberPreferences(): Promise<void> {
    const { profileId } = state;
    if (!profileId || !state.titles.some(({ info }) => isWatched(info.type))) return;
    try {
        await writeSaved(profileId, null, PREFERENCES_TEXT, await profileService.getMyPlaybackPreferences(server));
    } catch (failure) {
        console.warn('Failed to keep the playback settings for offline use', failure);
    }
}

async function keepForOffline(): Promise<void> {
    await rememberProfiles(server);
    await rememberPreferences();
    const answer = await fetch('/offline-files.json', { cache: 'no-store' });
    if (!answer.ok || !answer.headers.get('content-type')?.includes('json')) return;
    await downloadsBridge()?.saveApp(await answer.json() as string[]);
}

export async function forgetEveryDownload(): Promise<void> {
    const bridge = downloadsBridge();
    if (!bridge) return;
    forgetLeftPlaces();
    await bridge.removeAll();
    closeDownloads();
    update(nothing);
}

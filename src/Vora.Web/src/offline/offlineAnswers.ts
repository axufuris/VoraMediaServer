import { AxiosError, type AxiosAdapter, type AxiosResponse } from 'axios';
import type { Annotation, NewAnnotation } from '../api/Books/annotationService';
import type { BookDetails, Bookmark, BookPages, BookStream, EbookAddress, ReadingPlace, ReadingState } from '../api/Books/bookService';
import type { ComicIssueDetails, ComicIssueItem, ComicPages, ComicPanel, ComicReadingState } from '../api/Comics/comicService';
import type { RecordPlayResponse } from '../api/Music/musicService';
import { deviceName } from '../api/client';
import { chapterAt } from '../utils/bookProgress';
import { ANNOTATIONS_TEXT, BOOKMARKS_TEXT, DETAILS_TEXT, isBookState, isComicState, isEpisodeState, kindOf, type DownloadedTitle, type EpisodeState, type TitleState } from './downloadInfo';
import { takeLeftPlaces } from './leftPlaces';
import { findDownload, getDownloads, openDownloads, rememberState } from './downloadManager';
import { isDownloadServer, offlineProfileId, readSaved, savedFileAddress, writeSaved } from './offlineMode';
import { changeNoted, noteProgress, type ProgressNote } from './progressList';
import { afterAudiobookPlace, afterComicPlace, afterEbookPlace, afterEpisodePlace, afterFinished, afterUnfinished } from './readingRules';

const LOCAL = 'local-';
const YEAR_MS = 365 * 24 * 60 * 60_000;
const NEEDS_SERVER = 'This needs your server, and you are offline.';

export interface OfflineRequest {
    method: string;
    path: string;
    params?: Record<string, string | number | boolean | undefined>;
    body?: object;
}

type Answer = object | null;

interface AskedTitle {
    profileId: string;
    title: DownloadedTitle;
    request: OfflineRequest;
    rest: string;
}

const notHere = (): never => { throw new AxiosError(NEEDS_SERVER, AxiosError.ERR_NETWORK); };

const farAhead = (): string => new Date(Date.now() + YEAR_MS).toISOString();

const fileOf = ({ profileId, title }: Pick<AskedTitle, 'profileId' | 'title'>, name: string, inside?: string): string =>
    savedFileAddress(profileId, title.download.key, name, inside);

const coverOf = (asked: Pick<AskedTitle, 'profileId' | 'title'>): string | null =>
    asked.title.info.coverName ? fileOf(asked, asked.title.info.coverName) : null;

async function readPackage<T>(asked: AskedTitle, name: string): Promise<T> {
    const { packageName } = asked.title.info;
    if (!packageName) return notHere();
    const answer = await fetch(fileOf(asked, packageName, name));
    return answer.ok ? await answer.json() as T : notHere();
}

const detailsOf = async <T extends BookDetails | ComicIssueDetails>(profileId: string, title: DownloadedTitle): Promise<T> =>
    await readSaved<T>(profileId, title.download.key, DETAILS_TEXT) ?? notHere();

const bookState = ({ title }: AskedTitle): ReadingState => (title.state && isBookState(title.state) ? title.state : notHere());

const comicState = ({ title }: AskedTitle): ComicReadingState => (title.state && isComicState(title.state) ? title.state : notHere());

async function note(asked: AskedTitle, entry: Omit<ProgressNote, 'id'>, next: TitleState | null): Promise<Answer> {
    if (!next) return asked.title.state;
    const body = asked.request.body as { secondsAgo?: number } | undefined;
    await noteProgress(asked.profileId, { ...entry, id: asked.title.info.id, kind: kindOf(asked.title.info.type) }, deviceName(), Date.now() - (body?.secondsAgo ?? 0) * 1000);
    await rememberState(asked.title.info.id, next);
    return next;
}

const soundOf = (asked: AskedTitle): string => (asked.title.info.parts.length > 0 ? fileOf(asked, asked.title.info.parts[0].name) : notHere());

const nowStamp = (): string => new Date().toISOString();

async function savedBook(asked: AskedTitle): Promise<BookDetails> {
    const details = await detailsOf<BookDetails>(asked.profileId, asked.title);
    const state = bookState(asked);
    return { ...details, coverUrl: coverOf(asked), otherEditions: [], state, progress: state.progress, isFinished: state.isFinished, positionSeconds: state.positionSeconds };
}

async function saveBookPlace(asked: AskedTitle): Promise<Answer> {
    const state = bookState(asked);
    const body = asked.request.body as ReadingPlace | { positionSeconds: number; playbackSpeed: number };
    if ('locator' in body) return note(asked, { action: 'Place', locator: body.locator, progress: body.progress }, afterEbookPlace(state, body, nowStamp()));
    const place = afterAudiobookPlace(state, asked.title.info.lengthSeconds, body, nowStamp());
    return note(asked, { action: 'Place', positionSeconds: body.positionSeconds }, place);
}

async function startOver(asked: AskedTitle): Promise<Answer> {
    const { state, info } = asked.title;
    if (!state) return notHere();
    const answer = await note(asked, { action: 'Unfinished' }, afterUnfinished(state));
    if (info.type === 'Audiobook') await note(asked, { action: 'Place', positionSeconds: 0 }, afterUnfinished(state));
    return answer;
}

const markFinished = (asked: AskedTitle): Promise<Answer> =>
    note(asked, { action: 'Finished' }, asked.title.state ? afterFinished(asked.title.state, nowStamp()) : notHere());

const markUnfinished = (asked: AskedTitle): Promise<Answer> =>
    note(asked, { action: 'Unfinished' }, asked.title.state ? afterUnfinished(asked.title.state) : notHere());

interface Marked {
    id: string;
    note?: string | null;
}

async function changeMark<T extends Marked>(asked: AskedTitle, text: string, id: string, change: Partial<T> | null): Promise<Answer> {
    if (!id.startsWith(LOCAL)) return notHere();
    const { profileId, title } = asked;
    const marks = await readSaved<T[]>(profileId, title.download.key, text) ?? [];
    await writeSaved(profileId, title.download.key, text, change ? marks.map(mark => (mark.id === id ? { ...mark, ...change } : mark)) : marks.filter(mark => mark.id !== id));
    await changeNoted(profileId, id.slice(LOCAL.length), change as Partial<ProgressNote> | null);
    return null;
}

async function addMark<T extends Marked>(asked: AskedTitle, text: string, entry: Omit<ProgressNote, 'id'>, make: (id: string) => T): Promise<T> {
    const { profileId, title } = asked;
    const key = await noteProgress(profileId, { ...entry, id: title.info.id }, deviceName());
    const mark = make(`${LOCAL}${key}`);
    const marks = await readSaved<T[]>(profileId, title.download.key, text) ?? [];
    await writeSaved(profileId, title.download.key, text, [...marks, mark]);
    return mark;
}

async function bookmarks(asked: AskedTitle, id?: string): Promise<Answer> {
    const { method, body } = asked.request;
    if (method === 'GET') return await readSaved<Bookmark[]>(asked.profileId, asked.title.download.key, BOOKMARKS_TEXT) ?? [];
    if (id) return changeMark<Bookmark>(asked, BOOKMARKS_TEXT, id, method === 'DELETE' ? null : { note: (body as Bookmark).note });
    const { positionSeconds, note: text } = body as Bookmark;
    const { chapters } = await detailsOf<BookDetails>(asked.profileId, asked.title);
    return addMark<Bookmark>(asked, BOOKMARKS_TEXT, { action: 'Bookmark', positionSeconds, note: text }, key =>
        ({ id: key, positionSeconds, note: text, chapterTitle: chapterAt(chapters, positionSeconds)?.title ?? null, createdAt: nowStamp() }));
}

async function annotations(asked: AskedTitle, id?: string): Promise<Answer> {
    const { method, body } = asked.request;
    if (method === 'GET') return await readSaved<Annotation[]>(asked.profileId, asked.title.download.key, ANNOTATIONS_TEXT) ?? [];
    if (id) {
        const { note: text, color } = (body ?? {}) as Pick<Annotation, 'note' | 'color'>;
        return changeMark<Annotation>(asked, ANNOTATIONS_TEXT, id, method === 'DELETE' ? null : { note: text, color });
    }
    const added = body as NewAnnotation;
    return addMark<Annotation>(asked, ANNOTATIONS_TEXT, {
        action: 'Annotation', annotationKind: added.kind, locator: added.locator, quotedText: added.quotedText, note: added.note, color: added.color,
    }, key => ({ ...added, id: key, createdAt: nowStamp() }));
}

async function bookPages(asked: AskedTitle): Promise<BookPages> {
    const pages = await readPackage<BookPages>(asked, 'pages.json');
    const name = asked.title.info.packageName ?? '';
    const addressOf = (path: string) => (path ? fileOf(asked, name, path) : '');
    const { progress, locator } = bookState(asked);
    const at = /"position":(\d+)/.exec(locator ?? '');
    return {
        ...pages,
        startPage: at ? Number(at[1]) - 1 : Math.round(progress * Math.max(0, pages.pages.length - 1)),
        expiresAt: farAhead(),
        pages: pages.pages.map(page => ({ ...page, smallUrl: addressOf(page.smallUrl), mediumUrl: addressOf(page.mediumUrl), largeUrl: addressOf(page.largeUrl), zoomUrl: addressOf(page.zoomUrl) })),
    };
}

async function bookAnswer(asked: AskedTitle): Promise<Answer> {
    const { request, rest, title } = asked;
    const [what, id] = rest.split('/');
    if (what === 'bookmarks') return bookmarks(asked, id);
    if (what === 'annotations' && id !== 'markdown') return annotations(asked, id);
    switch (`${request.method} ${rest}`) {
        case 'GET ': return savedBook(asked);
        case 'GET state': return bookState(asked);
        case 'GET pages': return bookPages(asked);
        case 'GET read-url': {
            if (request.params?.audiobookId || !title.info.packageName) return notHere();
            const address: EbookAddress = { baseUrl: `${fileOf(asked, title.info.packageName)}/`, expiresAt: farAhead() };
            return address;
        }
        case 'GET stream-url': {
            const [first] = title.info.parts;
            if (!first) return notHere();
            const stream: BookStream = {
                url: fileOf(asked, first.name), kind: 'File', contentType: 'audio/mpeg', lengthSeconds: title.info.lengthSeconds, speed: 1, expiresAt: farAhead(),
                parts: title.info.parts.map(part => ({ url: fileOf(asked, part.name), startSeconds: part.startSeconds, durationSeconds: part.durationSeconds })),
            };
            return stream;
        }
        case 'POST progress': return saveBookPlace(asked);
        case 'POST finished': return markFinished(asked);
        case 'POST unfinished': return markUnfinished(asked);
        case 'POST start-over': return startOver(asked);
        default: return notHere();
    }
}

async function savedNeighbour(profileId: string, issue: ComicIssueItem | null | undefined): Promise<ComicIssueItem | null> {
    const title = issue && findDownload(issue.id);
    if (!title || title.download.state !== 'saved' || !title.state || !isComicState(title.state)) return null;
    const { pageIndex, progress, isFinished } = title.state;
    return { ...issue, hidesSpoilers: false, pageIndex, progress, isFinished, coverUrl: coverOf({ profileId, title }) };
}

async function savedIssue(asked: AskedTitle): Promise<ComicIssueDetails> {
    const details = await detailsOf<ComicIssueDetails>(asked.profileId, asked.title);
    const state = comicState(asked);
    return {
        ...details,
        coverUrl: coverOf(asked),
        versions: details.versions.slice(0, 1),
        previous: await savedNeighbour(asked.profileId, details.previous),
        next: await savedNeighbour(asked.profileId, details.next),
        state,
        pageIndex: state.pageIndex,
        progress: state.progress,
        isFinished: state.isFinished,
    };
}

async function comicPages(asked: AskedTitle): Promise<ComicPages> {
    const pages = await readPackage<ComicPages>(asked, 'pages.json');
    const name = asked.title.info.packageName ?? '';
    const addressOf = (path: string) => (path ? fileOf(asked, name, path) : '');
    const state = comicState(asked);
    return {
        ...pages,
        startPage: state.isFinished ? 0 : state.pageIndex,
        expiresAt: farAhead(),
        pages: pages.pages.map(page => ({
            ...page,
            smallUrl: addressOf(page.smallUrl),
            mediumUrl: addressOf(page.mediumUrl),
            largeUrl: addressOf(page.largeUrl),
            panelsUrl: `/api/comics/issues/${asked.title.info.id}/saved-panels/${page.index}`,
            textUrl: null,
        })),
    };
}

export function turnedAround(panels: ComicPanel[]): ComicPanel[] {
    const rows: ComicPanel[][] = [];
    for (const panel of panels) {
        const row = rows.at(-1);
        const last = row?.at(-1);
        const middle = panel.top + panel.height / 2;
        if (row && last && middle > last.top && middle < last.top + last.height) row.push(panel);
        else rows.push([panel]);
    }
    return rows.flatMap(row => row.reverse());
}

async function comicPanels(asked: AskedTitle, index: string): Promise<Answer> {
    const found = (await readPackage<Record<string, { panels: ComicPanel[] } | undefined>>(asked, 'panels.json'))[index];
    if (!found) return { panels: [] };
    const { direction } = await detailsOf<ComicIssueDetails>(asked.profileId, asked.title);
    const wanted = String(asked.request.params?.rightToLeft) === 'true';
    return { panels: wanted === (direction === 'RightToLeft') ? found.panels : turnedAround(found.panels) };
}

async function comicAnswer(asked: AskedTitle): Promise<Answer> {
    const { request, rest } = asked;
    const [what, index] = rest.split('/');
    if (what === 'saved-panels') return comicPanels(asked, index);
    switch (`${request.method} ${rest}`) {
        case 'GET ': return savedIssue(asked);
        case 'GET state': return comicState(asked);
        case 'GET pages': return comicPages(asked);
        case 'POST progress': {
            const { pageIndex } = request.body as { pageIndex: number };
            const { pageCount } = await detailsOf<ComicIssueDetails>(asked.profileId, asked.title);
            return note(asked, { action: 'Place', pageIndex }, afterComicPlace(comicState(asked), pageCount, pageIndex, nowStamp()));
        }
        case 'POST finished': return markFinished(asked);
        case 'DELETE finished': return markUnfinished(asked);
        case 'POST start-over': return startOver(asked);
        default: return notHere();
    }
}

async function trackAnswer(asked: AskedTitle): Promise<Answer> {
    const { request, rest, title, profileId } = asked;
    switch (`${request.method} ${rest}`) {
        case 'POST play': return { url: soundOf(asked), quality: null };
        case 'POST played': {
            const { durationListenedSeconds, completed } = request.body as { durationListenedSeconds: number; completed: boolean };
            await noteProgress(profileId, { id: title.info.id, action: 'Played', playedSeconds: durationListenedSeconds, completed }, deviceName());
            return { recorded: true, outcome: 'Recorded' } satisfies RecordPlayResponse;
        }
        default: return notHere();
    }
}

async function episodeAnswer(asked: AskedTitle): Promise<Answer> {
    const { request, rest, title } = asked;
    const state: EpisodeState = title.state && isEpisodeState(title.state) ? title.state : notHere();
    switch (`${request.method} ${rest}`) {
        case 'GET audio': return { url: soundOf(asked) };
        case 'POST state': {
            const { positionSeconds, isPlayed } = request.body as { positionSeconds: number; isPlayed?: boolean };
            if (isPlayed === undefined) return note(asked, { action: 'Place', positionSeconds }, afterEpisodePlace(state, title.info.lengthSeconds, positionSeconds, nowStamp()));
            return note(asked, { action: isPlayed ? 'Finished' : 'Unfinished', positionSeconds }, isPlayed ? { ...afterFinished(state, nowStamp()), positionSeconds: 0 } : afterUnfinished(state));
        }
        default: return notHere();
    }
}

const TITLE_PATH = /^\/(books|comics\/issues|music\/tracks|podcasts\/episodes)\/([0-9a-f-]{36})(?:\/(.*))?$/i;

const ANSWERS: Record<string, (asked: AskedTitle) => Promise<Answer>> = {
    books: bookAnswer,
    'comics/issues': comicAnswer,
    'music/tracks': trackAnswer,
    'podcasts/episodes': episodeAnswer,
};

let settling: Promise<void> = Promise.resolve();

function settleLeftPlaces(profileId: string): Promise<void> {
    settling = settling.then(async () => {
        for (const { path, body } of takeLeftPlaces(profileId)) {
            try {
                await answerTitle(profileId, { method: 'POST', path, body });
            } catch (error) {
                console.warn('Failed to keep the place a title was left at', error);
            }
        }
    });
    return settling;
}

export async function answerOffline(request: OfflineRequest): Promise<Answer> {
    const profileId = offlineProfileId();
    if (!profileId) return notHere();
    await openDownloads(profileId);
    if (request.method === 'GET') await settleLeftPlaces(profileId);
    return answerTitle(profileId, request);
}

async function answerTitle(profileId: string, request: OfflineRequest): Promise<Answer> {
    const found = TITLE_PATH.exec(request.path.split('?')[0]);
    if (!found) return notHere();
    const title = findDownload(found[2]);
    if (!title || title.download.state !== 'saved' || getDownloads().isLocked) return notHere();
    const asked: AskedTitle = { profileId, title, request, rest: found[3] ?? '' };
    return ANSWERS[found[1].toLowerCase()](asked);
}

export const offlineAdapter = (serverId?: string): AxiosAdapter => async config => {
    if (!isDownloadServer(serverId)) return notHere();
    const body = typeof config.data === 'string' && config.data ? JSON.parse(config.data) as object : undefined;
    const data = await answerOffline({
        method: (config.method ?? 'get').toUpperCase(),
        path: config.url ?? '',
        params: config.params as OfflineRequest['params'],
        body,
    });
    const answer: AxiosResponse<Answer> = { data, status: 200, statusText: 'OK', headers: {}, config };
    return answer;
};

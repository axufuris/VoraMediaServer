import type { BookChapter, ReadingState } from '../api/Books/bookService';
import type { ComicReadingState } from '../api/Comics/comicService';
import type { EpisodeState } from './downloadInfo';

const EBOOK_FINISHED_FROM = 0.97;
const READING_AGAIN_FROM = 0.02;
const PEEK_BEFORE = 0.001;
const ENDING_SECONDS = 30;
const HEARD_FROM_SECONDS = 30;
const CREDITS_TITLES = ['closingcredits', 'endcredits', 'credits', 'outro', 'endcredit', 'closing'];
const WATCHED_FROM = 0.9;
const RESUMES_FROM_SECONDS = 30;

interface Marks {
    isFinished: boolean;
    timesFinished: number;
    finishedAt?: string | null;
}

const marksAfter = (state: Marks, finished: boolean, now: string): Marks => ({
    isFinished: finished,
    timesFinished: state.timesFinished + (finished && !state.isFinished ? 1 : 0),
    finishedAt: finished ? (state.isFinished ? state.finishedAt : now) : null,
});

export function afterEbookPlace(state: ReadingState, place: { locator: string; progress: number }, now: string): ReadingState | null {
    const savesNothing = state.isFinished ? place.progress < READING_AGAIN_FROM : !state.lastListenedAt && place.progress < PEEK_BEFORE;
    if (savesNothing) return null;
    return { ...state, ...marksAfter(state, place.progress >= EBOOK_FINISHED_FROM, now), startedAt: state.startedAt ?? now, locator: place.locator, progress: place.progress, lastListenedAt: now };
}

function endOfAudiobook(lengthSeconds: number, chapters: BookChapter[]): number {
    if (lengthSeconds <= ENDING_SECONDS) return lengthSeconds - 1;
    const end = lengthSeconds - ENDING_SECONDS;
    const last = chapters.at(-1);
    const isCredits = last !== undefined && CREDITS_TITLES.includes(last.title.toLowerCase().replace(/[^a-z]/g, ''));
    return isCredits && last.startSeconds >= lengthSeconds / 2 ? Math.min(end, last.startSeconds) : end;
}

export function afterAudiobookPlace(
    state: ReadingState, lengthSeconds: number, chapters: BookChapter[], place: { positionSeconds: number; playbackSpeed: number }, now: string,
): ReadingState | null {
    if (place.positionSeconds < HEARD_FROM_SECONDS && (state.isFinished || !state.lastListenedAt)) return null;
    const end = endOfAudiobook(lengthSeconds, chapters);
    const finished = lengthSeconds > 0 && place.positionSeconds >= end;
    return {
        ...state,
        ...marksAfter(state, finished, now),
        startedAt: state.startedAt ?? now,
        positionSeconds: place.positionSeconds,
        playbackSpeed: place.playbackSpeed,
        progress: lengthSeconds > 0 ? Math.min(1, place.positionSeconds / lengthSeconds) : 0,
        lastListenedAt: now,
    };
}

export function afterEpisodePlace(state: EpisodeState, lengthSeconds: number, positionSeconds: number, now: string): EpisodeState {
    const isFinished = state.isFinished || (lengthSeconds > 0 && positionSeconds >= lengthSeconds - ENDING_SECONDS);
    return {
        ...state,
        positionSeconds,
        progress: isFinished ? 1 : lengthSeconds > 0 ? Math.min(1, positionSeconds / lengthSeconds) : 0,
        isFinished,
        timesFinished: state.timesFinished + (isFinished && !state.isFinished ? 1 : 0),
        lastListenedAt: now,
    };
}

export function afterVideoPlace(state: EpisodeState, lengthSeconds: number, positionSeconds: number, now: string): EpisodeState {
    const isComplete = lengthSeconds > 0 && positionSeconds >= lengthSeconds * WATCHED_FROM;
    const isUnderWay = !isComplete && positionSeconds >= RESUMES_FROM_SECONDS;
    const isFinished = isComplete || (state.isFinished && !isUnderWay);
    return {
        ...state,
        positionSeconds: isUnderWay ? positionSeconds : 0,
        progress: isFinished ? 1 : isUnderWay && lengthSeconds > 0 ? Math.min(1, positionSeconds / lengthSeconds) : 0,
        isFinished,
        timesFinished: state.timesFinished + (isComplete && !state.isFinished ? 1 : 0),
        lastListenedAt: now,
    };
}

export function afterComicPlace(state: ComicReadingState, pageCount: number, pageIndex: number, now: string): ComicReadingState | null {
    const atTheEnd = pageIndex >= pageCount - 1;
    const progress = pageCount <= 1 ? 1 : Math.min(1, pageIndex / (pageCount - 1));
    const savesNothing = !atTheEnd && (state.isFinished ? pageIndex === 0 || progress >= 0.5 : pageIndex === 0 && !state.lastReadAt);
    if (savesNothing) return null;
    return { ...state, ...marksAfter(state, atTheEnd, now), startedAt: state.startedAt ?? now, pageIndex, progress, lastReadAt: now };
}

type Reading = ReadingState | ComicReadingState | EpisodeState;

export const afterFinished = <T extends Reading>(state: T, now: string): T =>
    ({ ...state, ...marksAfter(state, true, now), ...('episodeId' in state ? { progress: 1 } : {}) });

const withoutPlace = (state: Reading) => ({ progress: 0, ...('pageIndex' in state ? { pageIndex: 0 } : { positionSeconds: 0 }) });

export const afterUnfinished = <T extends Reading>(state: T): T =>
    ({ ...state, isFinished: false, finishedAt: null, ...('bookId' in state ? {} : withoutPlace(state)) });

export const afterStartOver = <T extends Reading>(state: T): T =>
    ({ ...afterUnfinished(state), ...withoutPlace(state), startedAt: null, ...('bookId' in state ? { locator: null } : {}) });

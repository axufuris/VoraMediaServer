import { useCallback, useEffect, useRef } from 'react';
import { bookService, type ReadingState } from '../../api/Books/bookService';
import { parseServerDate } from '../../utils/serverTime';
import { announceSavedPlace } from '../Books/savedPlace';
import { pageOfPlace } from './pagePlaces';
import { savedPlace } from './readerNotes';

const RETRY_MS = 15_000;

interface UnsavedPlace {
    locator: string;
    progress: number;
    readAt: number;
}

interface ReadingPlaceOptions {
    bookId: string;
    serverId?: string;
    opened: ReadingState;
    onMovedElsewhere: (state: ReadingState) => Promise<boolean>;
}

const chapterOrPage = (locator: string | null | undefined): string | number | undefined => pageOfPlace(locator) ?? savedPlace(locator)?.href;

const timeOf = (state: ReadingState): number => (state.lastListenedAt ? parseServerDate(state.lastListenedAt)?.getTime() : undefined) ?? 0;

export function useReadingPlace({ bookId, serverId, opened, onMovedElsewhere }: ReadingPlaceOptions): (locator: string, progress: number) => void {
    const unsaved = useRef<UnsavedPlace | null>(null);
    const here = useRef(opened.locator ?? null);
    const savedAt = useRef(timeOf(opened));
    const checking = useRef(false);
    const sending = useRef(false);
    const retry = useRef(0);
    const moved = useRef(onMovedElsewhere);
    useEffect(() => { moved.current = onMovedElsewhere; }, [onMovedElsewhere]);

    const send = useCallback(async function sendPlace(leaving = false): Promise<void> {
        const place = unsaved.current;
        if (!place || (!leaving && (checking.current || sending.current))) return;
        const secondsAgo = Math.round((Date.now() - place.readAt) / 1000);
        const body = { locator: place.locator, progress: place.progress, ...(secondsAgo > 1 ? { secondsAgo } : {}) };
        window.clearTimeout(retry.current);
        if (leaving || document.hidden) {
            unsaved.current = null;
            bookService.savePlaceWhileLeaving(bookId, body, serverId);
            return;
        }
        sending.current = true;
        try {
            const state = await bookService.savePlace(bookId, body, serverId);
            savedAt.current = Math.max(savedAt.current, timeOf(state));
            if (unsaved.current === place) unsaved.current = null;
            announceSavedPlace({ state, serverId });
        } catch (error) {
            console.warn('Failed to save the place in the book', error);
            retry.current = window.setTimeout(() => { void sendPlace(); }, RETRY_MS);
            return;
        } finally {
            sending.current = false;
        }
        await sendPlace();
    }, [bookId, serverId]);

    useEffect(() => {
        const onVisible = async () => {
            if (document.hidden || checking.current) return;
            checking.current = true;
            try {
                const state = await bookService.getState(bookId, serverId);
                const changedElsewhere = timeOf(state) > savedAt.current && state.locator != null && state.locator !== here.current;
                savedAt.current = Math.max(savedAt.current, timeOf(state));
                if (changedElsewhere && chapterOrPage(state.locator) !== chapterOrPage(here.current) && await moved.current(state)) {
                    unsaved.current = null;
                    here.current = state.locator ?? null;
                }
            } catch (error) {
                console.warn('Failed to check the place in the book', error);
            } finally {
                checking.current = false;
                void send();
            }
        };
        const listener = () => { void onVisible(); };
        const onLeaving = () => { void send(true); };
        document.addEventListener('visibilitychange', listener);
        window.addEventListener('pagehide', onLeaving);
        return () => {
            document.removeEventListener('visibilitychange', listener);
            window.removeEventListener('pagehide', onLeaving);
        };
    }, [bookId, send, serverId]);

    return useCallback((locator: string, progress: number) => {
        here.current = locator;
        unsaved.current = { locator, progress, readAt: Date.now() };
        void send();
    }, [send]);
}

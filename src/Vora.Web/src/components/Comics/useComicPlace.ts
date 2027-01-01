import { useCallback, useEffect, useRef, type RefObject } from 'react';
import { comicService, type ComicReadingState } from '../../api/Comics/comicService';
import { serverTimeMs } from '../../utils/serverTime';
import { announceSavedComic } from './savedPlace';

const SAVE_EVERY_MS = 5_000;
const RETRY_MS = 15_000;

interface UnsavedPage {
    pageIndex: number;
    readAt: number;
}

interface ComicPlaceOptions {
    issueId: string;
    serverId?: string;
    opened: ComicReadingState;
    voice?: RefObject<string | null>;
    onMovedElsewhere: (state: ComicReadingState) => Promise<boolean>;
}

export function useComicPlace({ issueId, serverId, opened, voice, onMovedElsewhere }: ComicPlaceOptions): (pageIndex: number) => void {
    const unsaved = useRef<UnsavedPage | null>(null);
    const here = useRef(opened.lastReadAt ? opened.pageIndex : -1);
    const savedAt = useRef(serverTimeMs(opened.lastReadAt));
    const sentAt = useRef(0);
    const busy = useRef(false);
    const timer = useRef(0);
    const moved = useRef(onMovedElsewhere);
    useEffect(() => { moved.current = onMovedElsewhere; }, [onMovedElsewhere]);

    const send = useCallback(async function sendPage(leaving = document.hidden): Promise<void> {
        window.clearTimeout(timer.current);
        const page = unsaved.current;
        if (!page || (busy.current && !leaving)) return;
        const secondsAgo = Math.round((Date.now() - page.readAt) / 1000);
        const body = { pageIndex: page.pageIndex, ...(secondsAgo > 1 ? { secondsAgo } : {}), ...(voice?.current ? { voice: voice.current } : {}) };
        if (leaving) {
            unsaved.current = null;
            comicService.savePlaceWhileLeaving(issueId, body, serverId);
            return;
        }
        busy.current = true;
        sentAt.current = Date.now();
        let wait = SAVE_EVERY_MS;
        try {
            const state = await comicService.savePlace(issueId, body, serverId);
            savedAt.current = Math.max(savedAt.current, serverTimeMs(state.lastReadAt));
            if (unsaved.current === page) unsaved.current = null;
            announceSavedComic(state);
        } catch (error) {
            console.warn('Failed to save the page', error);
            wait = RETRY_MS;
        } finally {
            busy.current = false;
        }
        if (unsaved.current) timer.current = window.setTimeout(() => { void sendPage(); }, wait);
    }, [issueId, serverId, voice]);

    useEffect(() => {
        const onVisibility = async () => {
            if (document.hidden) {
                void send();
                return;
            }
            if (busy.current) return;
            busy.current = true;
            try {
                const state = await comicService.getState(issueId, serverId);
                const readAt = serverTimeMs(state.lastReadAt);
                const changedElsewhere = readAt > savedAt.current && !state.isFinished && state.pageIndex !== here.current;
                savedAt.current = Math.max(savedAt.current, readAt);
                if (changedElsewhere && await moved.current(state)) {
                    unsaved.current = null;
                    here.current = state.pageIndex;
                }
            } catch (error) {
                console.warn('Failed to check the page', error);
            } finally {
                busy.current = false;
                void send();
            }
        };
        const listener = () => { void onVisibility(); };
        const onLeaving = () => { void send(true); };
        document.addEventListener('visibilitychange', listener);
        window.addEventListener('pagehide', onLeaving);
        return () => {
            document.removeEventListener('visibilitychange', listener);
            window.removeEventListener('pagehide', onLeaving);
        };
    }, [issueId, send, serverId]);

    useEffect(() => () => { void send(); }, [send]);

    return useCallback((pageIndex: number) => {
        if (pageIndex === here.current && !unsaved.current) return;
        here.current = pageIndex;
        unsaved.current = { pageIndex, readAt: Date.now() };
        if (busy.current) return;
        window.clearTimeout(timer.current);
        timer.current = window.setTimeout(() => { void send(); }, Math.max(0, sentAt.current + SAVE_EVERY_MS - Date.now()));
    }, [send]);
}

import { useCallback, useEffect, useRef, useState } from 'react';
import { profileService } from '../../../api/Users/profileService';
import type { BookListItem, BookUpNext } from '../../../api/Books/bookService';
import { usePlayer } from '../../../contexts/usePlayer';
import { bookPlayable } from '../../../utils/playables';
import { isEbook } from '../../../utils/bookProgress';
import { useBookUpNext } from '../../Books/useBookUpNext';

const COUNTDOWN_SECONDS = 10;

export interface NextBook {
    upNext: BookUpNext | null;
    secondsLeft: number | null;
    cancel: () => void;
}

interface NextBookOptions {
    bookId: string;
    serverId?: string;
    hasEnded: boolean;
    stopsHere: boolean;
}

const followsOn = (upNext: BookUpNext | null): BookListItem | null =>
    upNext?.kind === 'NextBook' && upNext.book && !isEbook(upNext.book) ? upNext.book : null;

export function useNextBook({ bookId, serverId, hasEnded, stopsHere }: NextBookOptions): NextBook {
    const { playMedia, isMinimized, setMinimized, queue, queueIndex } = usePlayer();
    const queueGoesOn = queue[queueIndex]?.id === bookId && queue[queueIndex + 1]?.playbackContextType === 'Audiobook';
    const upNext = useBookUpNext(bookId, serverId, hasEnded && !queueGoesOn);
    const next = followsOn(upNext);
    const [secondsLeft, setSecondsLeft] = useState<number | null>(null);

    const stop = useRef<() => void>(() => undefined);
    const play = useRef<() => void>(() => undefined);
    useEffect(() => {
        play.current = () => {
            if (!next) return;
            playMedia(bookPlayable(next, serverId));
            setMinimized(isMinimized);
        };
    }, [isMinimized, next, playMedia, serverId, setMinimized]);

    const nextId = next?.id;
    useEffect(() => {
        if (!hasEnded || stopsHere || !nextId) return;
        let timer = 0;
        let current = true;
        profileService.getMyReadingPreferences(serverId)
            .then(({ autoPlayNextBook }) => {
                if (!current || !autoPlayNextBook) return;
                let left = COUNTDOWN_SECONDS;
                setSecondsLeft(left);
                timer = window.setInterval(() => {
                    left -= 1;
                    setSecondsLeft(left);
                    if (left > 0) return;
                    window.clearInterval(timer);
                    play.current();
                }, 1000);
                stop.current = () => window.clearInterval(timer);
            })
            .catch(error => console.warn('Failed to read the reading settings', error));
        return () => {
            current = false;
            window.clearInterval(timer);
            setSecondsLeft(null);
        };
    }, [hasEnded, nextId, serverId, stopsHere]);

    const cancel = useCallback(() => {
        stop.current();
        setSecondsLeft(null);
    }, []);

    return { upNext, secondsLeft, cancel };
}

import { useCallback, useEffect, useMemo, useState } from 'react';
import { recapService, type WrittenFromBook } from '../../api/Books/recapService';

const ASK_AGAIN_MS = 2000;

export interface WrittenControls<T extends WrittenFromBook> {
    written: T | null;
    failed: boolean;
    refresh: () => void;
    make: () => Promise<void>;
    turnOn: () => Promise<void>;
    turnOff: () => Promise<void>;
}

type Ask<T> = (bookId: string, serverId?: string) => Promise<T>;

export function useWrittenFromBook<T extends WrittenFromBook>(get: Ask<T>, start: Ask<T>, bookId: string, serverId?: string): WrittenControls<T> {
    const [written, setWritten] = useState<T | null>(null);
    const [failed, setFailed] = useState(false);
    const [asked, setAsked] = useState(0);
    const making = written?.state === 'Making';

    useEffect(() => {
        let current = true;
        const timer = window.setTimeout(() => {
            get(bookId, serverId)
                .then(found => { if (current) { setWritten(found); setFailed(false); } })
                .catch((error: Error) => { if (current) console.warn('What was written about the book could not be asked for', error); })
                .finally(() => { if (current && making) setAsked(count => count + 1); });
        }, making ? ASK_AGAIN_MS : 0);
        return () => { current = false; window.clearTimeout(timer); };
    }, [asked, bookId, get, making, serverId]);

    const attempt = useCallback(async (work: () => Promise<T>) => {
        setFailed(false);
        try {
            setWritten(await work());
        } catch (error) {
            console.error('The recap or the characters could not be changed', error);
            setFailed(true);
        }
    }, []);
    const refresh = useCallback(() => setAsked(count => count + 1), []);
    const make = useCallback(() => attempt(() => start(bookId, serverId)), [attempt, bookId, serverId, start]);
    const turnOn = useCallback(() => attempt(async () => {
        await recapService.setOn(true, serverId);
        return start(bookId, serverId);
    }), [attempt, bookId, serverId, start]);
    const turnOff = useCallback(() => attempt(async () => {
        await recapService.setOn(false, serverId);
        return get(bookId, serverId);
    }), [attempt, bookId, get, serverId]);

    return useMemo(() => ({ written, failed, refresh, make, turnOn, turnOff }), [failed, make, refresh, turnOff, turnOn, written]);
}

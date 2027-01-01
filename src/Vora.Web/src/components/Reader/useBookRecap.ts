import { useCallback, useEffect, useMemo, useState } from 'react';
import { recapService, type BookRecap } from '../../api/Books/recapService';

const ASK_AGAIN_MS = 2000;

export interface RecapControls {
    recap: BookRecap;
    failed: boolean;
    refresh: () => void;
    make: () => Promise<void>;
    turnOn: () => Promise<void>;
    turnOff: () => Promise<void>;
}

export function useBookRecap(bookId: string, serverId?: string): RecapControls | undefined {
    const [recap, setRecap] = useState<BookRecap | null>(null);
    const [failed, setFailed] = useState(false);
    const [asked, setAsked] = useState(0);
    const making = recap?.state === 'Making';

    useEffect(() => {
        let current = true;
        const timer = window.setTimeout(() => {
            recapService.get(bookId, serverId)
                .then(found => { if (current) { setRecap(found); setFailed(false); } })
                .catch((error: Error) => { if (current) console.warn('The recap could not be asked for', error); })
                .finally(() => { if (current && making) setAsked(count => count + 1); });
        }, making ? ASK_AGAIN_MS : 0);
        return () => { current = false; window.clearTimeout(timer); };
    }, [asked, bookId, making, serverId]);

    const attempt = useCallback(async (work: () => Promise<BookRecap>) => {
        setFailed(false);
        try {
            setRecap(await work());
        } catch (error) {
            console.error('The recap could not be changed', error);
            setFailed(true);
        }
    }, []);
    const refresh = useCallback(() => setAsked(count => count + 1), []);
    const make = useCallback(() => attempt(() => recapService.make(bookId, serverId)), [attempt, bookId, serverId]);
    const turnOn = useCallback(() => attempt(async () => {
        await recapService.setOn(true, serverId);
        return recapService.make(bookId, serverId);
    }), [attempt, bookId, serverId]);
    const turnOff = useCallback(() => attempt(async () => {
        await recapService.setOn(false, serverId);
        return recapService.get(bookId, serverId);
    }), [attempt, bookId, serverId]);

    return useMemo(() => (recap?.isAvailable ? { recap, failed, refresh, make, turnOn, turnOff } : undefined), [failed, make, recap, refresh, turnOff, turnOn]);
}

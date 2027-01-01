import { useCallback, useRef, useState } from 'react';

export type SavingState = 'idle' | 'saving' | 'saved' | 'failed';

export function useSaving() {
    const tail = useRef<Promise<void>>(Promise.resolve());
    const open = useRef(0);
    const newest = useRef(new Map<string, number>());
    const failed = useRef(new Map<string, () => Promise<void>>());
    const [state, setState] = useState<SavingState>('idle');

    const save = useCallback((key: string, work: () => Promise<void>) => {
        const turn = (newest.current.get(key) ?? 0) + 1;
        newest.current.set(key, turn);
        failed.current.delete(key);
        open.current++;
        setState('saving');
        tail.current = tail.current
            .then(async () => {
                if (newest.current.get(key) === turn) await work();
            })
            .catch(error => {
                console.error('Failed to save the panels', error);
                if (newest.current.get(key) === turn) failed.current.set(key, work);
            })
            .then(() => {
                open.current--;
                if (open.current === 0) setState(failed.current.size > 0 ? 'failed' : 'saved');
            });
        return tail.current;
    }, []);

    const retry = useCallback(() => {
        [...failed.current].forEach(([key, work]) => void save(key, work));
    }, [save]);

    const settle = useCallback(async () => {
        await tail.current;
        return failed.current.size === 0;
    }, []);

    return { state, save, retry, settle };
}

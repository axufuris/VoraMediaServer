import { useCallback, useMemo, useRef, useState } from 'react';

export interface Selection {
    isOn: boolean;
    ids: ReadonlySet<string>;
    start: () => void;
    stop: () => void;
    toggle: (id: string) => void;
    choose: (ids: string[]) => void;
}

export function useSelection(): Selection {
    const [ids, setIds] = useState<ReadonlySet<string> | null>(null);
    return useMemo(() => ({
        isOn: ids !== null,
        ids: ids ?? new Set<string>(),
        start: () => setIds(new Set()),
        stop: () => setIds(null),
        toggle: id => setIds(known => {
            const next = new Set(known);
            if (!next.delete(id)) next.add(id);
            return next;
        }),
        choose: chosen => setIds(new Set(chosen)),
    }), [ids]);
}

export interface HeldReload {
    reload: () => void;
    whileHeld: (work: () => Promise<void>) => Promise<void>;
}

export function useHeldReload(reload: () => void): HeldReload {
    const held = useRef(false);
    return {
        reload: useCallback(() => { if (!held.current) reload(); }, [reload]),
        whileHeld: useCallback(async work => {
            held.current = true;
            try {
                await work();
            } finally {
                held.current = false;
                reload();
            }
        }, [reload]),
    };
}

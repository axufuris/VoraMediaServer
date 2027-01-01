import { useCallback, useRef, useState } from 'react';

const ADDRESSES_KEPT_MS = 60 * 60_000;

export function usePageAddresses<T>(opened: T, renew: () => Promise<T>, onGivenUp?: (page: number) => void): [T, (page: number) => void] {
    const [pages, setPages] = useState(opened);
    const renewal = useRef<{ busy: boolean; at: number; failed: Set<number>; reported: Set<number> }>({ busy: false, at: 0, failed: new Set(), reported: new Set() });

    const onPageFailed = useCallback((page: number) => {
        const last = renewal.current;
        if (last.busy) return;
        if (Date.now() - last.at > ADDRESSES_KEPT_MS) last.failed.clear();
        if (last.failed.has(page)) {
            if (!last.reported.has(page)) onGivenUp?.(page);
            last.reported.add(page);
            return;
        }
        last.failed.add(page);
        last.busy = true;
        renew()
            .then(fresh => {
                last.at = Date.now();
                setPages(fresh);
            })
            .catch(error => console.warn('Failed to renew the page addresses', error))
            .finally(() => { last.busy = false; });
    }, [onGivenUp, renew]);

    return [pages, onPageFailed];
}

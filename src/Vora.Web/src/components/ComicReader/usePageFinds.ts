import { useEffect, useRef, useState } from 'react';
import { useLatestCallback } from '../../hooks/useLatestCallback';
import type { ComicReaderPage } from './comicPages';

export type FindOnPage<T> = (address: string, rightToLeft: boolean) => Promise<T[]>;

interface PageFindsOptions<T> {
    what: string;
    pages: ComicReaderPage[];
    addressOf: (page: ComicReaderPage) => string | undefined;
    around: number[];
    rightToLeft: boolean;
    find: FindOnPage<T> | undefined;
    isEmptyWhenFailed: boolean;
    onFailed?: (page: number) => void;
}

const NONE: never[] = [];

export function usePageFinds<T>({ what, pages, addressOf, around, rightToLeft, find, isEmptyWhenFailed, onFailed }: PageFindsOptions<T>) {
    const [found, setFound] = useState<Record<string, T[]>>({});
    const asked = useRef(new Set<string>());
    const keyOf = (address: string) => `${address}|${rightToLeft}`;
    const ask = useLatestCallback((wanted: number[]) => {
        for (const at of wanted) {
            const page = pages[at];
            const address = page && addressOf(page);
            if (!find || !address) continue;
            const key = keyOf(address);
            if (asked.current.has(key)) continue;
            asked.current.add(key);
            find(address, rightToLeft)
                .then(items => setFound(before => ({ ...before, [key]: items })))
                .catch(error => {
                    console.warn(`Failed to find the ${what} on page ${page.index + 1}`, error);
                    if (isEmptyWhenFailed) setFound(before => ({ ...before, [key]: NONE }));
                    else asked.current.delete(key);
                    onFailed?.(page.index);
                });
        }
    });
    const wanted = find ? around.join() : '';
    useEffect(() => {
        if (wanted) ask(wanted.split(',').map(Number));
    }, [ask, wanted, rightToLeft, pages]);

    return (at: number): T[] | undefined => {
        const address = pages[at] && addressOf(pages[at]);
        return address ? found[keyOf(address)] : NONE;
    };
}

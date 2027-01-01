import { useEffect, useRef, useState } from 'react';
import { useLatestCallback } from '../../hooks/useLatestCallback';
import type { ComicReaderPage } from './comicPages';
import type { ComicPanel } from './guidedView';

export type FindPanels = (address: string, rightToLeft: boolean) => Promise<ComicPanel[]>;

const NO_PANELS: ComicPanel[] = [];

export function useGuidedPanels(pages: ComicReaderPage[], around: number[], rightToLeft: boolean, find: FindPanels | undefined, onFailed?: (page: number) => void) {
    const [found, setFound] = useState<Record<string, ComicPanel[]>>({});
    const asked = useRef(new Set<string>());
    const keyOf = (address: string) => `${address}|${rightToLeft}`;
    const ask = useLatestCallback((wanted: number[]) => {
        for (const at of wanted) {
            const page = pages[at];
            if (!find || !page?.panelsAddress) continue;
            const key = keyOf(page.panelsAddress);
            if (asked.current.has(key)) continue;
            asked.current.add(key);
            find(page.panelsAddress, rightToLeft)
                .catch(error => {
                    console.warn(`Failed to find the panels on page ${page.index + 1}`, error);
                    onFailed?.(page.index);
                    return NO_PANELS;
                })
                .then(panels => setFound(before => ({ ...before, [key]: panels })))
                .catch(() => undefined);
        }
    });
    const wanted = find ? around.join() : '';
    useEffect(() => {
        if (wanted) ask(wanted.split(',').map(Number));
    }, [ask, wanted, rightToLeft, pages]);

    return (at: number): ComicPanel[] | undefined => {
        const address = pages[at]?.panelsAddress;
        return address ? found[keyOf(address)] : NO_PANELS;
    };
}

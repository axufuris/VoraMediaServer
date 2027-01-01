export type ReadingKind = 'comic' | 'book';

export interface ComicReaderPage {
    index: number;
    address: string;
    thumbnailAddress: string;
    width: number;
    height: number;
    isDoublePage: boolean;
    isCredits?: boolean;
    panelsAddress?: string;
    textAddress?: string;
    sharpAddress?: string;
    sharpFrom?: number;
}

export interface PageSize {
    width: number;
    height: number;
}

export type PageSizes = Record<number, PageSize>;

const UNKNOWN_PAGE: PageSize = { width: 800, height: 1200 };

export function isKnown(size: PageSize): boolean {
    return size.width > 0 && size.height > 0;
}

export function sizeOf(pages: ComicReaderPage[], at: number, measured: PageSizes): PageSize {
    if (isKnown(pages[at])) return pages[at];
    return measured[at] ?? UNKNOWN_PAGE;
}

function standsAlone(pages: ComicReaderPage[], at: number, measured: PageSizes): boolean {
    const size = sizeOf(pages, at, measured);
    return at === 0 || pages[at].isDoublePage || size.width > size.height;
}

export function buildSpreads(pages: ComicReaderPage[], inPairs: boolean, measured: PageSizes = {}): number[][] {
    const spreads: number[][] = [];
    for (let at = 0; at < pages.length; at++) {
        const paired = inPairs && at + 1 < pages.length && !standsAlone(pages, at, measured) && !standsAlone(pages, at + 1, measured);
        spreads.push(paired ? [at, at + 1] : [at]);
        if (paired) at++;
    }
    return spreads;
}

export function spreadHolding(spreads: number[][], page: number): number {
    return Math.max(0, spreads.findIndex(spread => spread.includes(page)));
}

export function addressesAround(pages: ComicReaderPage[], spread: number[], ahead = 3): string[] {
    const first = spread[0];
    const last = spread[spread.length - 1];
    return [...pages.slice(last + 1, last + 1 + ahead), ...pages.slice(Math.max(0, first - 1), first)].map(page => page.address);
}

import { describe, expect, it } from 'vitest';
import { addressesAround, buildSpreads, sizeOf, spreadHolding } from './comicPages';
import { madeUpPages } from './madeUpPages';

describe('buildSpreads', () => {
    it('shows every page alone when pages are not in pairs', () => {
        expect(buildSpreads(madeUpPages(3), false)).toEqual([[0], [1], [2]]);
    });

    it('keeps the cover alone and pairs the rest', () => {
        expect(buildSpreads(madeUpPages(6), true)).toEqual([[0], [1, 2], [3, 4], [5]]);
    });

    it('keeps a wide page alone and starts pairing again after it', () => {
        expect(buildSpreads(madeUpPages(8, [3]), true)).toEqual([[0], [1, 2], [3], [4, 5], [6, 7]]);
        expect(buildSpreads(madeUpPages(6, [2]), true)).toEqual([[0], [1], [2], [3, 4], [5]]);
    });

    it('learns that a page is wide once its picture has loaded', () => {
        const pages = madeUpPages(4).map(page => page.index === 2 ? { ...page, width: 0, height: 0 } : page);
        expect(buildSpreads(pages, true)).toEqual([[0], [1, 2], [3]]);
        expect(buildSpreads(pages, true, { 2: { width: 1600, height: 1200 } })).toEqual([[0], [1], [2], [3]]);
    });

    it('has nothing to show without pages', () => {
        expect(buildSpreads([], true)).toEqual([]);
    });
});

it('finds the spread holding a page', () => {
    expect(spreadHolding([[0], [1, 2], [3]], 2)).toBe(1);
    expect(spreadHolding([[0], [1, 2], [3]], 9)).toBe(0);
});

it('fetches the next three pages and the one before', () => {
    const pages = madeUpPages(8);
    expect(addressesAround(pages, [3, 4])).toEqual([5, 6, 7, 2].map(at => pages[at].address));
    expect(addressesAround(pages, [0])).toEqual([1, 2, 3].map(at => pages[at].address));
    expect(addressesAround(pages, [7])).toEqual([pages[6].address]);
});

it('uses an ordinary page shape until the size is known', () => {
    const pages = madeUpPages(1).map(page => ({ ...page, width: 0, height: 0 }));
    expect(sizeOf(pages, 0, {})).toEqual({ width: 800, height: 1200 });
    expect(sizeOf(pages, 0, { 0: { width: 10, height: 20 } })).toEqual({ width: 10, height: 20 });
});

import { describe, expect, it } from 'vitest';
import { clampZoom, fitPages, fitsInside, scrollForShare, shareAt, steppedZoom, wheelZoom } from './pageFit';
import { columnWidth, pageAt, pagesInView, pagesSeen, pageTops, placeAt, positionOf, readingPage } from './pageColumn';

const page = { width: 800, height: 1200 };

describe('fitPages', () => {
    it('shows the whole page inside any screen', () => {
        for (const view of [{ width: 390, height: 844 }, { width: 1440, height: 900 }, { width: 3440, height: 1440 }]) {
            for (const sizes of [[page], [page, page], [{ width: 1600, height: 1200 }]]) {
                expect(fitsInside(fitPages(sizes, 'page', view), view)).toBe(true);
            }
        }
    });

    it('fills the width, fills the height, or keeps the size', () => {
        const view = { width: 1600, height: 900 };
        expect(fitPages([page], 'width', view)).toEqual({ width: 1600, height: 2400 });
        expect(fitPages([page], 'height', view)).toEqual({ width: 600, height: 900 });
        expect(fitPages([page, page], 'original', view)).toEqual({ width: 1600, height: 1200 });
    });

    it('gives two pages of different sizes one height', () => {
        expect(fitPages([page, { width: 400, height: 600 }], 'original', { width: 1, height: 1 })).toEqual({ width: 1600, height: 1200 });
    });
});

describe('zoom', () => {
    it('stays between the whole page and five times', () => {
        expect(clampZoom(0.2)).toBe(1);
        expect(clampZoom(20)).toBe(5);
        expect(steppedZoom(1, -1)).toBe(1);
        expect(steppedZoom(1, 1)).toBeGreaterThan(1);
    });

    it('goes in when the wheel turns away and out when it turns back', () => {
        expect(wheelZoom(2, -100, false)).toBeGreaterThan(2);
        expect(wheelZoom(2, 100, false)).toBeLessThan(2);
        expect(wheelZoom(2, 3, true)).toBeCloseTo(wheelZoom(2, 96, false));
    });

    it('keeps the point under the pointer where it is', () => {
        const share = shareAt(0, 700, 600, 1000);
        const scroll = scrollForShare(share, 700, 1800, 1000);
        expect(shareAt(scroll, 700, 1800, 1000)).toBeCloseTo(share);
    });
});

describe('the webtoon column', () => {
    const tops = pageTops([page, { width: 800, height: 400 }, page], 400);

    it('stacks pages at one width', () => {
        expect(tops).toEqual([0, 600, 800, 1400]);
        expect(columnWidth(3440, 1)).toBe(800);
        expect(columnWidth(390, 2)).toBe(780);
    });

    it('knows which pages are on screen', () => {
        expect([pageAt(tops, 0), pageAt(tops, 600), pageAt(tops, 9999)]).toEqual([0, 1, 2]);
        expect(pagesInView(tops, 500, 400)).toEqual([0, 2]);
    });

    it('keeps its place when the width changes', () => {
        const wider = pageTops([page, { width: 800, height: 400 }, page], 800);
        expect(positionOf(wider, placeAt(tops, 700))).toBe(1400);
    });

    it('counts a page as seen once its end has been on screen', () => {
        expect(pagesSeen(tops, 0, 500)).toBe(0);
        expect(pagesSeen(tops, 300, 500)).toBe(2);
        expect(readingPage(tops, 300, 500)).toBe(0);
        expect(readingPage(tops, 900, 500)).toBe(2);
    });
});

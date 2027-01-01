import { describe, expect, it } from 'vitest';
import { pageFor, pageOfPlace, placeOfPage } from './pagePlaces';

describe('the place in a book of pages', () => {
    it('is a page number with how far through it is', () => {
        expect(placeOfPage(0, 11).locations).toEqual({ position: 1, totalProgression: 0 });
        expect(placeOfPage(10, 11).locations).toEqual({ position: 11, totalProgression: 1 });
        expect(pageOfPlace(JSON.stringify(placeOfPage(4, 11)))).toBe(4);
        expect(placeOfPage(0, 1).locations.totalProgression).toBe(1);
    });

    it('comes from the progress when it was saved in another file', () => {
        expect(pageFor(JSON.stringify({ href: 'one.xhtml', locations: { position: 3 } }), 0.5, 11)).toBe(5);
        expect(pageFor(null, 1, 11)).toBe(10);
        expect(pageFor(JSON.stringify(placeOfPage(40, 41)), 1, 11)).toBe(10);
    });
});

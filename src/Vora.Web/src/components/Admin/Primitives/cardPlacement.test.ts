import { describe, expect, it } from 'vitest';
import { columnsThatFit, placeCards } from './cardPlacement';

const ends = (heights: number[], columnOf: number[], columns: number): number[] =>
    heights.reduce((totals, height, i) => { totals[columnOf[i]] += height; return totals; }, Array<number>(columns).fill(0));

describe('columnsThatFit', () => {
    it('fits whole cards and the gaps between them', () => {
        expect(columnsThatFit(767, 768, 24, 5)).toBe(1);
        expect(columnsThatFit(1559, 768, 24, 5)).toBe(1);
        expect(columnsThatFit(1560, 768, 24, 5)).toBe(2);
        expect(columnsThatFit(3200, 768, 24, 5)).toBe(4);
    });

    it('opens no more columns than there are cards', () => {
        expect(columnsThatFit(3200, 768, 24, 2)).toBe(2);
        expect(columnsThatFit(3200, 768, 24, 0)).toBe(1);
        expect(columnsThatFit(0, 768, 24, 3)).toBe(1);
    });
});

describe('placeCards', () => {
    it('puts a short card under the short one beside a tall one', () => {
        expect(placeCards([300, 700, 250], 2)).toEqual([0, 1, 0]);
    });

    it('ends the columns as level as they can be', () => {
        const heights = [400, 100, 300, 200];
        expect(ends(heights, placeCards(heights, 2), 2)).toEqual([500, 500]);
    });

    it('keeps the first card in the first column and uses one column when only one fits', () => {
        expect(placeCards([100, 900, 50], 3)[0]).toBe(0);
        expect(placeCards([100, 900], 1)).toEqual([0, 0]);
        expect(placeCards([], 2)).toEqual([]);
    });

    it('fills the shortest column when there are too many cards to try every way', () => {
        const heights = Array<number>(60).fill(100);
        expect(ends(heights, placeCards(heights, 3), 3)).toEqual([2000, 2000, 2000]);
    });
});

import { describe, expect, it } from 'vitest';
import { movedCrop, squareCrop } from './squareCrop';

describe('squareCrop', () => {
    it('starts with the largest square in the middle', () => {
        expect(squareCrop({ width: 1600, height: 800 }, 1)).toEqual({ x: 0.25, y: 0, width: 0.5, height: 1 });
        expect(squareCrop({ width: 300, height: 400 }, 1)).toEqual({ x: 0, y: 0.125, width: 1, height: 0.75 });
    });

    it('zooms around what is shown and never leaves the picture', () => {
        const size = { width: 1000, height: 1000 };
        const zoomed = squareCrop(size, 2);
        expect(zoomed).toEqual({ x: 0.25, y: 0.25, width: 0.5, height: 0.5 });

        const corner = movedCrop(zoomed, 9, -9);
        expect(corner).toEqual({ x: 0, y: 0.5, width: 0.5, height: 0.5 });
        expect(squareCrop(size, 1, corner)).toEqual({ x: 0, y: 0, width: 1, height: 1 });
    });
});

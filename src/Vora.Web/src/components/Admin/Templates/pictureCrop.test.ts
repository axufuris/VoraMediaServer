import { describe, expect, it } from 'vitest';
import { positionsThatMatter, visiblePart } from './pictureCrop';

describe('positionsThatMatter', () => {
    it('leaves out top and bottom for a wide picture that fills the screen', () => {
        expect(positionsThatMatter(16 / 9, false)).toEqual(['center', 'left', 'right']);
    });

    it('offers every side for a square picture', () => {
        expect(positionsThatMatter(1, false)).toEqual(['center', 'left', 'right', 'top', 'bottom']);
    });

    it('leaves out left and right for a wide picture shown whole', () => {
        expect(positionsThatMatter(16 / 9, true)).toEqual(['center', 'top', 'bottom']);
    });
});

describe('visiblePart', () => {
    it('is the whole picture on a screen of its shape', () => {
        expect(visiblePart(16 / 9, 16 / 9, 'left')).toEqual({ left: 0, top: 0, width: 100, height: 100 });
    });

    it('sits at the side that is kept', () => {
        expect(visiblePart(2, 1, 'left').left).toBe(0);
        expect(visiblePart(2, 1, 'center').left).toBe(25);
        expect(visiblePart(2, 1, 'right')).toEqual({ left: 50, top: 0, width: 50, height: 100 });
        expect(visiblePart(1, 2, 'bottom')).toEqual({ left: 0, top: 50, width: 100, height: 50 });
    });
});

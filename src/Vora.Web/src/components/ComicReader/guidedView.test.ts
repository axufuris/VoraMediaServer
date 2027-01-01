import { describe, expect, it } from 'vitest';
import { cameraOn, guidedSteps, stepAt } from './guidedView';

const page = { width: 1000, height: 1500 };
const view = { width: 1500, height: 900 };
const panel = { left: 0.5, top: 0, width: 0.5, height: 0.2 };

describe('guided view', () => {
    it('starts with the whole page when asked to', () => {
        expect(guidedSteps([panel], true)).toEqual([null, panel]);
        expect(guidedSteps([panel], false)).toEqual([panel]);
        expect(guidedSteps([], false)).toEqual([null]);
        expect(guidedSteps(undefined, true)).toEqual([null]);
    });

    it('keeps a step within the page', () => {
        expect(stepAt('last', 4)).toBe(3);
        expect(stepAt(9, 4)).toBe(3);
        expect(stepAt(1, 4)).toBe(1);
    });

    it('fits the whole page in the middle of the screen', () => {
        expect(cameraOn(null, page, view)).toEqual({ width: 600, height: 900, x: 450, y: 0 });
    });

    it('puts a panel in the middle and keeps it inside the screen', () => {
        const camera = cameraOn(panel, page, view);
        expect(camera.x + camera.width * 0.75).toBeCloseTo(view.width / 2);
        expect(camera.y + camera.height * 0.1).toBeCloseTo(view.height / 2);
        expect(camera.width * panel.width).toBeLessThanOrEqual(view.width);
        expect(camera.height * panel.height).toBeLessThanOrEqual(view.height);
        expect(camera.width).toBeGreaterThan(600);
    });

    it('does not enlarge a tiny panel until it is blurred', () => {
        expect(cameraOn({ left: 0, top: 0, width: 0.05, height: 0.05 }, page, view).width).toBe(2000);
    });
});

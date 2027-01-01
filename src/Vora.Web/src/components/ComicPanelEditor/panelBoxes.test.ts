import { expect, it } from 'vitest';
import { between, isLargeEnough, moved, reordered, resized, splitInTwo } from './panelBoxes';

const panel = { left: 0.2, top: 0.2, width: 0.4, height: 0.4 };

it('keeps a moved panel on the page', () => {
    expect(moved(panel, { x: 0.1, y: -0.1 })).toEqual({ left: 0.3, top: 0.1, width: 0.4, height: 0.4 });
    expect(moved(panel, { x: 5, y: -5 })).toEqual({ left: 0.6, top: 0, width: 0.4, height: 0.4 });
});

it('moves only the edges of the handle and never turns a panel inside out', () => {
    expect(resized(panel, 'se', { x: 0.1, y: 0.2 })).toEqual({ left: 0.2, top: 0.2, width: 0.5, height: 0.6 });
    expect(resized(panel, 'n', { x: 0.3, y: -0.9 })).toEqual({ left: 0.2, top: 0, width: 0.4, height: 0.6 });
    expect(resized(panel, 'w', { x: 0.9, y: 0 })).toEqual({ left: 0.58, top: 0.2, width: 0.02, height: 0.4 });
});

it('draws from any corner and leaves the page alone beyond its edge', () => {
    expect(between({ x: 0.5, y: 0.6 }, { x: 0.1, y: 1.4 })).toEqual({ left: 0.1, top: 0.6, width: 0.4, height: 0.4 });
    expect(isLargeEnough(between({ x: 0.5, y: 0.5 }, { x: 0.505, y: 0.9 }))).toBe(false);
});

it('splits into halves in reading order', () => {
    expect(splitInTwo(panel, 'sideBySide', false).map(half => half.left)).toEqual([0.2, 0.4]);
    expect(splitInTwo(panel, 'sideBySide', true).map(half => half.left)).toEqual([0.4, 0.2]);
    expect(splitInTwo(panel, 'stacked', true).map(half => half.top)).toEqual([0.2, 0.4]);
});

it('puts a panel at another place in the order', () => {
    const three = [0, 0.1, 0.2].map(left => ({ ...panel, left }));
    expect(reordered(three, 2, 0).map(each => each.left)).toEqual([0.2, 0, 0.1]);
    expect(reordered(three, 0, 1).map(each => each.left)).toEqual([0.1, 0, 0.2]);
});

import type { ComicPanel } from '../ComicReader/guidedView';

export type Handle = 'n' | 's' | 'e' | 'w' | 'ne' | 'nw' | 'se' | 'sw';

export interface PagePoint {
    x: number;
    y: number;
}

export const HANDLES: Handle[] = ['nw', 'n', 'ne', 'e', 'se', 's', 'sw', 'w'];
export const MOST_PANELS = 60;
const SMALLEST_SIDE = 0.02;

const clamp = (value: number, from: number, to: number) => Math.min(to, Math.max(from, value));
const tidy = (value: number) => Math.round(value * 10_000) / 10_000;

function fromEdges(left: number, top: number, right: number, bottom: number): ComicPanel {
    const from = { left: tidy(left), top: tidy(top) };
    return { ...from, width: tidy(tidy(right) - from.left), height: tidy(tidy(bottom) - from.top) };
}

export function moved(panel: ComicPanel, by: PagePoint): ComicPanel {
    return { ...panel, left: tidy(clamp(panel.left + by.x, 0, 1 - panel.width)), top: tidy(clamp(panel.top + by.y, 0, 1 - panel.height)) };
}

export function resized(panel: ComicPanel, handle: Handle, by: PagePoint): ComicPanel {
    let { left, top } = panel;
    let right = left + panel.width;
    let bottom = top + panel.height;
    if (handle.includes('w')) left = clamp(left + by.x, 0, right - SMALLEST_SIDE);
    if (handle.includes('e')) right = clamp(right + by.x, left + SMALLEST_SIDE, 1);
    if (handle.includes('n')) top = clamp(top + by.y, 0, bottom - SMALLEST_SIDE);
    if (handle.includes('s')) bottom = clamp(bottom + by.y, top + SMALLEST_SIDE, 1);
    return fromEdges(left, top, right, bottom);
}

export function between(one: PagePoint, other: PagePoint): ComicPanel {
    const x = [clamp(one.x, 0, 1), clamp(other.x, 0, 1)];
    const y = [clamp(one.y, 0, 1), clamp(other.y, 0, 1)];
    return fromEdges(Math.min(...x), Math.min(...y), Math.max(...x), Math.max(...y));
}

export function isLargeEnough(panel: ComicPanel): boolean {
    return panel.width >= SMALLEST_SIDE && panel.height >= SMALLEST_SIDE;
}

export function splitInTwo(panel: ComicPanel, way: 'sideBySide' | 'stacked', rightToLeft: boolean): ComicPanel[] {
    const { left, top } = panel;
    const right = left + panel.width;
    const bottom = top + panel.height;
    if (way === 'stacked') {
        const middle = (top + bottom) / 2;
        return [fromEdges(left, top, right, middle), fromEdges(left, middle, right, bottom)];
    }
    const middle = (left + right) / 2;
    const halves = [fromEdges(left, top, middle, bottom), fromEdges(middle, top, right, bottom)];
    return rightToLeft ? halves.reverse() : halves;
}

export function reordered(panels: ComicPanel[], from: number, to: number): ComicPanel[] {
    const rest = panels.filter((_, at) => at !== from);
    return [...rest.slice(0, to), panels[from], ...rest.slice(to)];
}

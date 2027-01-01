import type { PageSize } from './comicPages';

export interface ComicPanel {
    left: number;
    top: number;
    width: number;
    height: number;
}

export interface Camera {
    width: number;
    height: number;
    x: number;
    y: number;
}

export type GuidedStep = number | 'last';

const WHOLE_PAGE: ComicPanel = { left: 0, top: 0, width: 1, height: 1 };
const ROOM_AROUND_PANEL = 0.94;
const DRAWN_WIDTH = 1600;
const MOST_ENLARGED = 2;

export function guidedSteps(panels: ComicPanel[] | undefined, wholePageFirst: boolean): (ComicPanel | null)[] {
    if (!panels || panels.length === 0) return [null];
    return wholePageFirst ? [null, ...panels] : panels;
}

export function stepAt(step: GuidedStep, steps: number): number {
    return step === 'last' ? steps - 1 : Math.min(step, steps - 1);
}

export function cameraOn(panel: ComicPanel | null, page: PageSize, view: PageSize): Camera {
    const { left, top, width, height } = panel ?? WHOLE_PAGE;
    const whole = Math.min(view.width / page.width, view.height / page.height);
    const sharp = MOST_ENLARGED * Math.min(page.width, DRAWN_WIDTH) / page.width;
    const close = ROOM_AROUND_PANEL * Math.min(view.width / (page.width * width), view.height / (page.height * height));
    const scale = panel ? Math.max(whole, Math.min(close, sharp)) : whole;
    const drawn = { width: page.width * scale, height: page.height * scale };
    return { ...drawn, x: view.width / 2 - drawn.width * (left + width / 2), y: view.height / 2 - drawn.height * (top + height / 2) };
}

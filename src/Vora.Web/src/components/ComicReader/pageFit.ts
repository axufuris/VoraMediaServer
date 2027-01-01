import type { PageSize } from './comicPages';

export type PageFit = 'page' | 'width' | 'height' | 'original';

export const MAX_ZOOM = 5;
export const TAP_ZOOM = 2.5;
const ZOOM_STEP = 1.25;
const WHEEL_SPEED = 0.0015;
const WHEEL_LINE_PX = 32;

export function clampZoom(zoom: number): number {
    return Math.min(MAX_ZOOM, Math.max(1, zoom));
}

export function steppedZoom(zoom: number, direction: 1 | -1): number {
    return clampZoom(direction > 0 ? zoom * ZOOM_STEP : zoom / ZOOM_STEP);
}

export function wheelZoom(zoom: number, delta: number, inLines: boolean): number {
    return clampZoom(zoom * Math.exp(-delta * (inLines ? WHEEL_LINE_PX : 1) * WHEEL_SPEED));
}

export function fitPages(sizes: PageSize[], fit: PageFit, view: PageSize): PageSize {
    const shape = sizes.reduce((sum, size) => sum + size.width / size.height, 0);
    const byWidth = { width: view.width, height: view.width / shape };
    const byHeight = { width: view.height * shape, height: view.height };
    if (fit === 'width') return byWidth;
    if (fit === 'height') return byHeight;
    if (fit === 'original') {
        const height = Math.max(...sizes.map(size => size.height));
        return { width: height * shape, height };
    }
    return byWidth.height <= view.height ? byWidth : byHeight;
}

export function fitsInside(content: PageSize, view: PageSize): boolean {
    return content.width <= view.width + 1 && content.height <= view.height + 1;
}

const roomBefore = (content: number, view: number) => Math.max(0, (view - content) / 2);

export function shareAt(scroll: number, at: number, content: number, view: number): number {
    return content > 0 ? (scroll + at - roomBefore(content, view)) / content : 0;
}

export function scrollForShare(share: number, at: number, content: number, view: number): number {
    return Math.max(0, share * content + roomBefore(content, view) - at);
}
